using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Replays a recorded session in 3D and draws 3D gaze heatmaps. For analysis on the PC, not for participants.
///
/// Use it in a separate "Replay" scene that contains:
///   - a copy of the Maze object with ONLY MazeCityGenerator (same settings as in the study scene)
///   - this component (on any object)
///   - a normal Camera (no XR Origin)
///
/// The maze is rebuilt from the seed in the session's _session.txt, so it is identical to what
/// the participant saw.
///
/// Controls (Game view):
///   Space = play/pause     Left/Right = -/+ 5 s     Up/Down = faster/slower
///   C = camera (first person / follow / free)     H = heatmap on/off     F12 = screenshot
///   Free camera: hold right mouse to look, WASD to move, Q/E down/up, Shift = faster
/// </summary>
[DefaultExecutionOrder(-200)]
public class SessionReplay : MonoBehaviour
{
    public enum CameraMode { FirstPerson, Follow, Free }
    public enum HeatmapSessions { ThisSession, AllSessionsSameMaze }
    public enum HeatmapCondition { All, Timed, Untimed }

    [Header("Session")]
    [Tooltip("Full path to a *_samples.csv file. In the Editor: right-click this component > Choose Session File...")]
    public string samplesFile = "";
    public MazeCityGenerator maze;
    public Camera viewCamera;

    [Header("Playback")]
    public float playbackSpeed = 1f;
    public bool playOnStart = true;
    public CameraMode cameraMode = CameraMode.Follow;

    [Header("What to show")]
    public bool showGazeRay = true;
    public bool showFixations = true;
    [Tooltip("Show only fixations from the last N seconds. 0 = all fixations so far.")]
    public float fixationTrailSeconds = 0f;
    public bool showPath = true;

    [Header("Fixations (same method as the MATLAB script)")]
    public float fixVelocityThreshold = 100f;
    public float minFixationDuration = 0.1f;

    [Header("3D heatmap")]
    public bool showHeatmap = false;
    public HeatmapSessions heatmapSessions = HeatmapSessions.ThisSession;
    public HeatmapCondition heatmapCondition = HeatmapCondition.All;
    [Tooltip("Size of the 3D cells the gaze points are grouped into (m).")]
    public float heatmapCellSize = 0.5f;
    [Tooltip("Leave the road out, so the buildings stand out more.")]
    public bool heatmapExcludeRoad = false;

    // ---- loaded data ----
    float[] t, dt;
    Vector3[] head, gazeOrigin, gazeDir, hit;
    Quaternion[] headRot;
    bool[] eye, hasHit;
    string[] hitCat, hitId;
    float[] timeRemaining;
    readonly List<(float time, string name, string detail)> events = new List<(float, string, string)>();
    readonly Dictionary<string, string> info = new Dictionary<string, string>();
    struct Fixation { public float start, end; public Vector3 point; public string category; public GameObject sphere; }
    readonly List<Fixation> fixations = new List<Fixation>();
    readonly List<Vector3> pathPoints = new List<Vector3>();
    readonly List<float> pathTimes = new List<float>();

    // ---- playback state ----
    float replayTime;
    bool playing;
    int index;
    string status = "";
    Transform ghost, ghostNose, ghostBody;
    CameraMode lastMode;
    LineRenderer gazeLine, pathLine;
    int pathFilled;
    Transform heatmapRoot;
    float yaw, pitch;
    readonly Dictionary<string, Material> colourMats = new Dictionary<string, Material>();

    static readonly CultureInfo C = CultureInfo.InvariantCulture;

    static readonly Dictionary<string, Color> AoiColours = new Dictionary<string, Color>
    {
        { "Building", new Color(0.3f, 0.5f, 1f) }, { "Sidewalk", new Color(0.6f, 0.6f, 0.6f) },
        { "Road", new Color(0.9f, 0.9f, 0.9f) },   { "Landmark", new Color(1f, 0.4f, 0.3f) },
        { "StreetProp", new Color(0.7f, 0.4f, 1f) }, { "Goal", new Color(0.2f, 1f, 0.3f) },
        { "Collectible", new Color(1f, 0.85f, 0.1f) }, { "Timer", new Color(1f, 0.2f, 0.8f) },
        { "Other", new Color(0.5f, 0.3f, 0.2f) }
    };

    // =====================================================================
    // Setup
    // =====================================================================

    void Awake()
    {
        if (maze == null) maze = FindAnyObjectByType<MazeCityGenerator>();
        if (maze != null) maze.generateOnAwake = false;
    }

    void Start()
    {
        if (viewCamera == null) viewCamera = Camera.main;
        if (viewCamera != null) viewCamera.stereoTargetEye = StereoTargetEyeMask.None; // PC screen only

        if (maze == null) { status = "No MazeCityGenerator in the scene."; return; }
        if (string.IsNullOrEmpty(samplesFile) || !File.Exists(samplesFile))
        {
            status = "Choose a session: right-click SessionReplay > Choose Session File... (or paste the path).";
            return;
        }

        try
        {
            LoadSession(samplesFile);
        }
        catch (Exception e)
        {
            status = "Could not load the session: " + e.Message;
            Debug.LogError(status + "\n" + e);
            return;
        }

        RebuildMaze();
        BuildVisuals();
        ComputeFixations();
        if (showHeatmap) BuildHeatmap();

        replayTime = 0f;
        playing = playOnStart;
        if (viewCamera != null)
        {
            Vector3 startPos = ToWorld(head[0]);
            viewCamera.transform.position = startPos + new Vector3(0f, 25f, -15f);
            viewCamera.transform.LookAt(startPos);
        }
    }

#if UNITY_EDITOR
    [ContextMenu("Choose Session File...")]
    void ChooseFile()
    {
        string folder = Path.Combine(Application.persistentDataPath, "MazeStudyData");
        string path = EditorUtility.OpenFilePanel("Choose a *_samples.csv file", folder, "csv");
        if (!string.IsNullOrEmpty(path))
        {
            samplesFile = path;
            EditorUtility.SetDirty(this);
        }
    }
#endif

    // =====================================================================
    // Loading
    // =====================================================================

    void LoadSession(string path)
    {
        string basePath = path.Substring(0, path.Length - "_samples.csv".Length);

        // Session info (seed etc.)
        info.Clear();
        if (File.Exists(basePath + "_session.txt"))
            foreach (string line in File.ReadAllLines(basePath + "_session.txt"))
            {
                int k = line.IndexOf(": ", StringComparison.Ordinal);
                if (k > 0) info[line.Substring(0, k).Trim()] = line.Substring(k + 2).Trim();
            }

        // Samples
        string[] lines = File.ReadAllLines(path);
        string[] header = lines[0].Split(',');
        int Col(string name) => Array.IndexOf(header, name);
        int cT = Col("time_s"), cDt = Col("dt_s");
        int cHx = Col("head_x"), cQx = Col("head_qx");
        int cEye = Col("eye_valid"), cOx = Col("gaze_origin_x"), cDx = Col("gaze_dir_x");
        int cId = Col("hit_id"), cCat = Col("hit_category"), cHitX = Col("hit_x");
        int cRem = Col("time_remaining_s");

        int n = lines.Length - 1;
        t = new float[n]; dt = new float[n];
        head = new Vector3[n]; headRot = new Quaternion[n];
        gazeOrigin = new Vector3[n]; gazeDir = new Vector3[n]; hit = new Vector3[n];
        eye = new bool[n]; hasHit = new bool[n];
        hitCat = new string[n]; hitId = new string[n];
        timeRemaining = new float[n];

        int count = 0;
        for (int i = 1; i < lines.Length; i++)
        {
            string[] f = lines[i].Split(',');
            if (f.Length < header.Length) continue;
            t[count] = P(f[cT]); dt[count] = P(f[cDt]);
            head[count] = V(f, cHx);
            headRot[count] = new Quaternion(P(f[cQx]), P(f[cQx + 1]), P(f[cQx + 2]), P(f[cQx + 3]));
            eye[count] = f[cEye] == "1";
            gazeOrigin[count] = V(f, cOx);
            gazeDir[count] = V(f, cDx).normalized;
            hitId[count] = f[cId];
            hitCat[count] = f[cCat];
            hasHit[count] = f[cHitX] != "";
            hit[count] = hasHit[count] ? V(f, cHitX) : Vector3.zero;
            timeRemaining[count] = cRem >= 0 && f[cRem] != "" ? P(f[cRem]) : -1f;
            count++;
        }
        Array.Resize(ref t, count); Array.Resize(ref dt, count);
        Array.Resize(ref head, count); Array.Resize(ref headRot, count);
        Array.Resize(ref gazeOrigin, count); Array.Resize(ref gazeDir, count); Array.Resize(ref hit, count);
        Array.Resize(ref eye, count); Array.Resize(ref hasHit, count);
        Array.Resize(ref hitCat, count); Array.Resize(ref hitId, count); Array.Resize(ref timeRemaining, count);
        if (count < 2) throw new Exception("the samples file has no data rows");

        // Events
        events.Clear();
        if (File.Exists(basePath + "_events.csv"))
        {
            string[] ev = File.ReadAllLines(basePath + "_events.csv");
            for (int i = 1; i < ev.Length; i++)
            {
                string[] f = ev[i].Split(',');
                if (f.Length >= 8) events.Add((P(f[0]), f[1], f[7]));
            }
        }

        status = $"Loaded {Path.GetFileName(path)}: {count} samples, {t[count - 1]:0.0} s";
        Debug.Log("SessionReplay: " + status);
    }

    static float P(string s) => float.Parse(s, NumberStyles.Float, C);
    static Vector3 V(string[] f, int c) => new Vector3(P(f[c]), P(f[c + 1]), P(f[c + 2]));

    void RebuildMaze()
    {
        if (info.TryGetValue("maze_seed", out string seedText) && int.TryParse(seedText, out int seed))
        {
            CheckSetting("maze_cells", $"{maze.width}x{maze.depth}");
            CheckSetting("tile_size_m", maze.tileSize.ToString(C));
            CheckSetting("loop_chance", maze.loopChance.ToString(C));
            CheckSetting("collectibles", maze.collectibleCount.ToString(C));
            maze.xrOrigin = null;
            maze.Generate(seed);
        }
        else
        {
            Debug.LogWarning("SessionReplay: no maze_seed in _session.txt; using the generator's current seed.");
            maze.Generate();
        }

        // Coins and goal start in their initial state
        maze.ResetCollectibles();
    }

    void CheckSetting(string key, string current)
    {
        if (info.TryGetValue(key, out string recorded) && recorded != current)
            Debug.LogWarning($"SessionReplay: the session was recorded with {key} = {recorded}, but the generator now has {current}. " +
                             "The maze may look different from what the participant saw.");
    }

    // =====================================================================
    // Visual objects
    // =====================================================================

    void BuildVisuals()
    {
        // Ghost: a head with a "nose" showing where the face points
        var g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        g.name = "ReplayGhost";
        Destroy(g.GetComponent<Collider>());
        g.transform.localScale = Vector3.one * 0.35f;
        g.GetComponent<Renderer>().sharedMaterial = Mat("ghost", new Color(0.2f, 0.8f, 1f));
        ghost = g.transform;

        var nose = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(nose.GetComponent<Collider>());
        nose.transform.SetParent(ghost, false);
        nose.transform.localPosition = new Vector3(0f, 0f, 0.6f);
        nose.transform.localScale = new Vector3(0.25f, 0.25f, 0.5f);
        nose.GetComponent<Renderer>().sharedMaterial = Mat("ghost", new Color(0.2f, 0.8f, 1f));
        ghostNose = nose.transform;

        // Body stays upright (follows only the walking position, not the head tilt)
        var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        Destroy(body.GetComponent<Collider>());
        body.name = "ReplayGhostBody";
        body.transform.localScale = new Vector3(0.45f, 0.75f, 0.45f);
        body.GetComponent<Renderer>().sharedMaterial = Mat("ghostbody", new Color(0.12f, 0.5f, 0.6f));
        ghostBody = body.transform;

        gazeLine = NewLine("GazeRay", 0.04f);
        pathLine = NewLine("Path", 0.12f);
        pathLine.sharedMaterial = Mat("path", new Color(0.1f, 0.9f, 1f));

        // Path points (every ~0.1 s)
        pathPoints.Clear(); pathTimes.Clear();
        float last = -1f;
        for (int i = 0; i < t.Length; i++)
        {
            if (t[i] - last < 0.1f) continue;
            last = t[i];
            Vector3 p = ToWorld(head[i]); p.y = 0.15f;
            pathPoints.Add(p); pathTimes.Add(t[i]);
        }
        pathFilled = 0;
    }

    LineRenderer NewLine(string name, float width)
    {
        var go = new GameObject(name);
        var lr = go.AddComponent<LineRenderer>();
        lr.widthMultiplier = width;
        lr.positionCount = 0;
        lr.useWorldSpace = true;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.sharedMaterial = Mat("line", Color.white);
        return lr;
    }

    void ComputeFixations()
    {
        foreach (var f in fixations) if (f.sphere != null) Destroy(f.sphere);
        fixations.Clear();

        var parent = new GameObject("ReplayFixations").transform;
        int i = 1;
        while (i < t.Length)
        {
            // Find a run of samples where the gaze moves slower than the threshold
            int s = i;
            while (i < t.Length && AngularVelocity(i) < fixVelocityThreshold) i++;
            int e = i - 1;
            if (e > s && t[e] + dt[e] - t[s] >= minFixationDuration)
            {
                Vector3 sum = Vector3.zero; int nHit = 0;
                var cats = new Dictionary<string, int>();
                for (int k = s; k <= e; k++)
                {
                    if (hasHit[k]) { sum += hit[k]; nHit++; }
                    cats[hitCat[k]] = cats.TryGetValue(hitCat[k], out int c) ? c + 1 : 1;
                }
                string cat = cats.OrderByDescending(kv => kv.Value).First().Key;
                if (nHit > 0 && cat != "Sky" && cat != "Timer")
                {
                    float dur = t[e] + dt[e] - t[s];
                    var sph = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    Destroy(sph.GetComponent<Collider>());
                    sph.name = $"Fixation_{t[s]:0.0}s_{cat}";
                    sph.transform.SetParent(parent, false);
                    sph.transform.position = ToWorld(sum / nHit);
                    sph.transform.localScale = Vector3.one * Mathf.Clamp(0.15f + dur * 0.5f, 0.15f, 1.2f);
                    sph.GetComponent<Renderer>().sharedMaterial = Mat(cat, AoiColours.TryGetValue(cat, out Color col) ? col : Color.gray);
                    sph.SetActive(false);
                    fixations.Add(new Fixation { start = t[s], end = t[e], point = sum / nHit, category = cat, sphere = sph });
                }
            }
            i++;
        }
        Debug.Log($"SessionReplay: {fixations.Count} fixations on objects (sky and timer left out).");
    }

    float AngularVelocity(int i)
    {
        float d = Mathf.Max(dt[i], 1e-4f);
        return Vector3.Angle(gazeDir[i - 1], gazeDir[i]) / d;
    }

    // =====================================================================
    // 3D heatmap
    // =====================================================================

    [ContextMenu("Rebuild Heatmap")]
    public void BuildHeatmap()
    {
        if (heatmapRoot != null) Destroy(heatmapRoot.gameObject);
        heatmapRoot = new GameObject("GazeHeatmap3D").transform;

        // Which sessions?
        var files = new List<string>();
        if (heatmapSessions == HeatmapSessions.ThisSession)
        {
            files.Add(samplesFile);
        }
        else
        {
            string root = Directory.GetParent(samplesFile).FullName;
            if (Path.GetFileName(root).StartsWith("P")) root = Directory.GetParent(root).FullName; // up from P03/ to MazeStudyData/
            string mySeed = info.TryGetValue("maze_seed", out string sd) ? sd : "";
            foreach (string f in Directory.GetFiles(root, "*_samples.csv", SearchOption.AllDirectories))
            {
                string sess = f.Substring(0, f.Length - "_samples.csv".Length) + "_session.txt";
                if (!File.Exists(sess)) continue;
                string[] lines = File.ReadAllLines(sess);
                string seed = Value(lines, "maze_seed"), cond = Value(lines, "condition");
                if (seed != mySeed) continue;
                if (heatmapCondition == HeatmapCondition.Timed && cond != "timed") continue;
                if (heatmapCondition == HeatmapCondition.Untimed && cond != "untimed") continue;
                files.Add(f);
            }
        }

        // Group gaze hit points into 3D cells, weighted by time
        var cells = new Dictionary<Vector3Int, (float w, Vector3 sum)>();
        foreach (string f in files) AddToCells(f, cells);
        if (cells.Count == 0) { status = "Heatmap: no gaze hits found."; return; }

        // Colour scale: 95th percentile = full red, so a few hot spots don't wash out the rest
        var weights = cells.Values.Select(c => c.w).OrderBy(w => w).ToList();
        float top = Mathf.Max(1e-4f, weights[Mathf.Clamp((int)(weights.Count * 0.95f), 0, weights.Count - 1)]);

        const int bins = 10;
        foreach (var kv in cells)
        {
            float v = Mathf.Clamp01(kv.Value.w / top);
            int bin = Mathf.Min(bins - 1, (int)(v * bins));
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(heatmapRoot, false);
            go.transform.position = ToWorld(kv.Value.sum / kv.Value.w);
            go.transform.localScale = Vector3.one * heatmapCellSize * (0.8f + 0.8f * v);
            go.GetComponent<Renderer>().sharedMaterial = Mat("heat" + bin, HeatColour((bin + 0.5f) / bins));
            go.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        heatmapRoot.gameObject.SetActive(showHeatmap);
        status = $"Heatmap: {files.Count} session(s), {cells.Count} cells " +
                 $"({heatmapSessions}, {heatmapCondition}). Red = top 5 % of looking time.";
        Debug.Log("SessionReplay: " + status);
    }

    void AddToCells(string file, Dictionary<Vector3Int, (float w, Vector3 sum)> cells)
    {
        string[] lines = File.ReadAllLines(file);
        string[] header = lines[0].Split(',');
        int cDt = Array.IndexOf(header, "dt_s"), cCat = Array.IndexOf(header, "hit_category"), cX = Array.IndexOf(header, "hit_x");
        for (int i = 1; i < lines.Length; i++)
        {
            string[] f = lines[i].Split(',');
            if (f.Length < header.Length || f[cX] == "") continue;
            string cat = f[cCat];
            if (cat == "Sky" || cat == "Timer" || (heatmapExcludeRoad && cat == "Road")) continue;
            Vector3 p = V(f, cX);
            float w = P(f[cDt]);
            var key = new Vector3Int(Mathf.FloorToInt(p.x / heatmapCellSize), Mathf.FloorToInt(p.y / heatmapCellSize), Mathf.FloorToInt(p.z / heatmapCellSize));
            cells.TryGetValue(key, out var c);
            cells[key] = (c.w + w, c.sum + p * w);
        }
    }

    static string Value(string[] lines, string key)
    {
        foreach (string l in lines)
            if (l.StartsWith(key + ": ")) return l.Substring(key.Length + 2).Trim();
        return "";
    }

    static Color HeatColour(float v)
    {
        // blue -> cyan -> yellow -> red
        if (v < 0.33f) return Color.Lerp(new Color(0.1f, 0.2f, 1f), new Color(0f, 0.9f, 1f), v / 0.33f);
        if (v < 0.66f) return Color.Lerp(new Color(0f, 0.9f, 1f), new Color(1f, 0.9f, 0f), (v - 0.33f) / 0.33f);
        return Color.Lerp(new Color(1f, 0.9f, 0f), new Color(1f, 0.1f, 0f), (v - 0.66f) / 0.34f);
    }

    // =====================================================================
    // Playback
    // =====================================================================

    void Update()
    {
        HandleKeys();
        if (t == null || ghost == null) return;

        if (playing)
        {
            replayTime += Time.deltaTime * playbackSpeed;
            if (replayTime >= t[t.Length - 1]) { replayTime = t[t.Length - 1]; playing = false; }
        }
        index = FindIndex(replayTime);

        // Ghost
        ghost.position = ToWorld(head[index]);
        ghost.rotation = ToWorldRot(headRot[index]);
        Vector3 feet = ghost.position; feet.y = maze.transform.position.y;
        ghostBody.position = feet + Vector3.up * 0.75f;
        ghostBody.rotation = Quaternion.Euler(0f, ghost.eulerAngles.y, 0f);

        // Gaze ray
        gazeLine.enabled = showGazeRay;
        if (showGazeRay)
        {
            Vector3 o = ToWorld(gazeOrigin[index]);
            Vector3 end = hasHit[index] ? ToWorld(hit[index]) : o + ToWorldDir(gazeDir[index]) * 30f;
            gazeLine.positionCount = 2;
            gazeLine.SetPosition(0, o); gazeLine.SetPosition(1, end);
            Color c = eye[index] ? new Color(0.2f, 1f, 0.3f) : new Color(1f, 0.6f, 0.1f);
            gazeLine.startColor = gazeLine.endColor = c;
            gazeLine.sharedMaterial.color = c;
        }

        // Fixations up to now
        foreach (var f in fixations)
        {
            bool visible = showFixations && f.start <= replayTime &&
                           (fixationTrailSeconds <= 0f || replayTime - f.end <= fixationTrailSeconds);
            if (f.sphere.activeSelf != visible) f.sphere.SetActive(visible);
        }

        // Path up to now
        pathLine.enabled = showPath;
        int k = 0;
        while (k < pathTimes.Count && pathTimes[k] <= replayTime) k++;
        if (k < pathFilled) pathFilled = k;
        pathLine.positionCount = k;
        for (int i = pathFilled; i < k; i++) pathLine.SetPosition(i, pathPoints[i]);
        pathFilled = k;

        UpdateCoinsAndGoal();
        if (heatmapRoot != null) heatmapRoot.gameObject.SetActive(showHeatmap);
    }

    void LateUpdate()
    {
        if (viewCamera == null || ghost == null) return;
        CameraMode modeThisFrame = cameraMode;
        switch (cameraMode)
        {
            case CameraMode.FirstPerson:
                viewCamera.transform.SetPositionAndRotation(ghost.position, ghost.rotation);
                viewCamera.fieldOfView = 90f;
                SetGhostVisible(false);
                break;

            case CameraMode.Follow:
                Vector3 fwd = ghost.forward; fwd.y = 0;
                if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
                fwd.Normalize();
                Vector3 target = ghost.position - fwd * 7f + Vector3.up * 6f;
                viewCamera.transform.position = Vector3.Lerp(viewCamera.transform.position, target, Time.deltaTime * 4f);
                viewCamera.transform.LookAt(ghost.position + fwd * 3f);
                viewCamera.fieldOfView = 60f;
                SetGhostVisible(true);
                break;

            case CameraMode.Free:
                if (lastMode != CameraMode.Free)
                {
                    Vector3 e = viewCamera.transform.eulerAngles;
                    yaw = e.y; pitch = e.x > 180f ? e.x - 360f : e.x;
                }
                FreeFly();
                viewCamera.fieldOfView = 60f;
                SetGhostVisible(true);
                break;
        }
        lastMode = modeThisFrame;
    }

    void SetGhostVisible(bool v)
    {
        foreach (var r in ghost.GetComponentsInChildren<Renderer>()) r.enabled = v;
        ghostBody.GetComponent<Renderer>().enabled = v;
    }

    void FreeFly()
    {
        var kb = Keyboard.current; var mouse = Mouse.current;
        if (kb == null || mouse == null) return;
        if (mouse.rightButton.isPressed)
        {
            Vector2 d = mouse.delta.ReadValue() * 0.15f;
            yaw += d.x; pitch = Mathf.Clamp(pitch - d.y, -89f, 89f);
        }
        viewCamera.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        float speed = (kb.leftShiftKey.isPressed ? 40f : 12f) * Time.deltaTime;
        Vector3 move = Vector3.zero;
        if (kb.wKey.isPressed) move += viewCamera.transform.forward;
        if (kb.sKey.isPressed) move -= viewCamera.transform.forward;
        if (kb.dKey.isPressed) move += viewCamera.transform.right;
        if (kb.aKey.isPressed) move -= viewCamera.transform.right;
        if (kb.eKey.isPressed) move += Vector3.up;
        if (kb.qKey.isPressed) move -= Vector3.up;
        viewCamera.transform.position += move * speed;
    }

    void UpdateCoinsAndGoal()
    {
        foreach (var c in maze.Collectibles)
        {
            float collectedAt = float.MaxValue;
            foreach (var e in events)
                if (e.name == "collectible_collected" && e.detail.StartsWith(c.id + " ")) { collectedAt = e.time; break; }
            bool collected = replayTime >= collectedAt;
            if (c.gameObject.activeSelf == collected) c.gameObject.SetActive(!collected);
        }
        if (maze.Goal != null && maze.CollectibleTotal > 0)
        {
            float unlock = float.MaxValue;
            foreach (var e in events) if (e.name == "goal_unlocked") { unlock = e.time; break; }
            bool locked = replayTime < unlock;
            if (maze.Goal.IsLocked != locked) maze.Goal.SetLocked(locked);
        }
    }

    void HandleKeys()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.spaceKey.wasPressedThisFrame) playing = !playing;
        if (kb.rightArrowKey.wasPressedThisFrame) replayTime += 5f;
        if (kb.leftArrowKey.wasPressedThisFrame) replayTime = Mathf.Max(0f, replayTime - 5f);
        if (kb.upArrowKey.wasPressedThisFrame) playbackSpeed = Mathf.Min(16f, playbackSpeed * 2f);
        if (kb.downArrowKey.wasPressedThisFrame) playbackSpeed = Mathf.Max(0.125f, playbackSpeed / 2f);
        if (kb.cKey.wasPressedThisFrame) cameraMode = (CameraMode)(((int)cameraMode + 1) % 3);
        if (kb.hKey.wasPressedThisFrame)
        {
            showHeatmap = !showHeatmap;
            if (showHeatmap && heatmapRoot == null && t != null) BuildHeatmap();
        }
        if (kb.f12Key.wasPressedThisFrame) Screenshot();
        if (t != null) replayTime = Mathf.Clamp(replayTime, 0f, t[t.Length - 1]);
    }

    void Screenshot()
    {
        string folder = Path.Combine(Application.persistentDataPath, "MazeStudyData", "Screenshots");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, $"replay_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        ScreenCapture.CaptureScreenshot(file);
        status = "Screenshot saved: " + file;
        Debug.Log("SessionReplay: " + status);
    }

    int FindIndex(float time)
    {
        int lo = 0, hi = t.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (t[mid] <= time) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    // =====================================================================
    // On-screen controls
    // =====================================================================

    void OnGUI()
    {
        var box = new GUIStyle(GUI.skin.box) { fontSize = 15, alignment = TextAnchor.UpperLeft, richText = true, padding = new RectOffset(10, 10, 6, 6) };

        string who = $"{Get("participant")} · {Get("condition")} · maze {Get("maze_label")} · run {Get("trial")}";
        string now = "";
        if (t != null)
        {
            string looking = hasHit[index] ? $"{hitId[index]} ({hitCat[index]})" : "Sky";
            string src = eye[index] ? "<color=#55ff66>eye</color>" : "<color=#ffa030>head</color>";
            string clock = timeRemaining[index] >= 0 ? $"   clock {timeRemaining[index]:0} s" : "";
            string lastEvent = "";
            foreach (var e in events) if (e.time <= replayTime && e.name != "tile_enter") lastEvent = $"{e.name} {e.detail} ({e.time:0.0} s)";
            now = $"\nt = {replayTime:0.0} / {t[t.Length - 1]:0.0} s   speed {playbackSpeed:0.###}x   {(playing ? "PLAYING" : "PAUSED")}{clock}\n" +
                  $"Looking at: {looking}   gaze from {src}\nLast event: {lastEvent}";
        }
        GUI.Box(new Rect(10, 10, 760, t != null ? 100 : 50), $"<b>{who}</b>{now}\n<size=12>{status}</size>", box);

        if (t == null) return;

        // Timeline slider
        float w = Screen.width - 40;
        replayTime = GUI.HorizontalSlider(new Rect(20, Screen.height - 70, w, 20), replayTime, 0f, t[t.Length - 1]);
        // Event ticks: coins (gold), decisions toward (green) / away (red)
        foreach (var e in events)
        {
            Color c;
            if (e.name == "collectible_collected") c = new Color(1f, 0.85f, 0.1f);
            else if (e.name == "decision") c = e.detail.Contains("toward") ? new Color(0.2f, 0.9f, 0.3f) : new Color(1f, 0.25f, 0.2f);
            else continue;
            float x = 20 + w * e.time / t[t.Length - 1];
            var old = GUI.color; GUI.color = c;
            GUI.DrawTexture(new Rect(x - 1, Screen.height - 85, 3, 12), Texture2D.whiteTexture);
            GUI.color = old;
        }

        var bs = new GUIStyle(GUI.skin.button) { fontSize = 13 };
        float y = Screen.height - 42, x0 = 20;
        if (GUI.Button(new Rect(x0, y, 80, 28), playing ? "Pause" : "Play", bs)) playing = !playing;
        if (GUI.Button(new Rect(x0 += 90, y, 120, 28), "Camera: " + cameraMode, bs)) cameraMode = (CameraMode)(((int)cameraMode + 1) % 3);
        showGazeRay = GUI.Toggle(new Rect(x0 += 130, y + 5, 90, 20), showGazeRay, " gaze ray");
        showFixations = GUI.Toggle(new Rect(x0 += 95, y + 5, 90, 20), showFixations, " fixations");
        showPath = GUI.Toggle(new Rect(x0 += 95, y + 5, 70, 20), showPath, " path");
        bool hm = GUI.Toggle(new Rect(x0 += 75, y + 5, 90, 20), showHeatmap, " heatmap");
        if (hm != showHeatmap) { showHeatmap = hm; if (showHeatmap && heatmapRoot == null) BuildHeatmap(); }
        GUI.Label(new Rect(x0 += 100, y + 5, 600, 20), "Space play · ←/→ 5 s · ↑/↓ speed · C camera · H heatmap · F12 screenshot");
    }

    string Get(string key) => info.TryGetValue(key, out string v) ? v : "?";

    // =====================================================================
    // Helpers
    // =====================================================================

    Vector3 ToWorld(Vector3 mazeLocal) => maze.transform.TransformPoint(mazeLocal);
    Vector3 ToWorldDir(Vector3 dir) => maze.transform.TransformDirection(dir);
    Quaternion ToWorldRot(Quaternion q) => maze.transform.rotation * q;

    Material Mat(string key, Color c)
    {
        if (colourMats.TryGetValue(key, out Material m)) return m;
        Shader s = Shader.Find("Universal Render Pipeline/Unlit");
        if (s == null) s = Shader.Find("Unlit/Color");
        m = new Material(s) { color = c };
        colourMats[key] = m;
        return m;
    }
}
