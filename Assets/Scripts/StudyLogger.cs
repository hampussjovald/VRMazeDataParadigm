using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

/// <summary>
/// Logs gaze and movement for one participant to CSV files, and handles collecting.
///
/// Files per session (in Application.persistentDataPath/MazeStudyData):
///   P01_main_20261208_101500_samples.csv  one row per frame: head pose, gaze ray, what the gaze hits, tile
///   P01_main_20261208_101500_events.csv   tile entries, decisions, dead ends, collectibles, goal
///   P01_main_20261208_101500_layout.csv   the maze grid with tile types, distances and collectibles
///   P01_main_20261208_101500_session.txt  settings and device info
///   summary.csv                            one row per session, appended (handy for statistics)
///
/// All numbers use '.' as the decimal separator, whatever the PC's language settings.
/// Positions and directions are in maze coordinates (metres).
///
/// Eye gaze comes from the OpenXR "Eye Gaze Interaction" profile. If no eye data is
/// available, the head direction is logged instead and gaze_source says "head".
/// </summary>
public class StudyLogger : MonoBehaviour
{
    public static StudyLogger Instance { get; private set; }

    [Header("Session")]
    public string participantId = "P01";
    [Tooltip("Condition name, e.g. timed / untimed. Set automatically by ConditionSession.")]
    public string condition = "main";
    [Tooltip("Which maze (A or B). Set automatically by ConditionSession.")]
    public string mazeLabel = "A";
    [Tooltip("Run number within the session (1 or 2). Set automatically by ConditionSession.")]
    public int trialNumber = 1;
    [Tooltip("Start logging as soon as Play starts. Otherwise press Enter on the PC keyboard (Backspace stops) or call StartTrial().")]
    public bool startOnPlay = false;
    [Tooltip("0 = no time limit")]
    public float timeLimitSeconds = 0f;

    [Header("References")]
    public MazeCityGenerator maze;
    [Tooltip("The XR camera (Main Camera inside the XR Origin).")]
    public Camera hmdCamera;
    [Tooltip("Optional. If set, the time on the clock is logged every frame.")]
    public MazeTimer timer;

    [Header("Collecting")]
    [Tooltip("A collectible is picked up when the participant's head comes this close (horizontally, metres).")]
    public float collectRadius = 1.2f;

    [Header("Gaze")]
    public bool useEyeTracking = true;
    public float maxGazeDistance = 300f;
    [Tooltip("Exclude the player's own layers (hands, controllers) so the gaze ray doesn't hit them.")]
    public LayerMask gazeLayers = ~0;

    [Header("Output")]
    public string folderName = "MazeStudyData";
    [Tooltip("Called when recording starts.")]
    public UnityEvent onTrialStarted;
    [Tooltip("Called when the trial ends for any reason (goal, time limit, aborted).")]
    public UnityEvent onTrialEnded;
    [Tooltip("Called with (collected, total) each time something is picked up. Use it for a counter or sound.")]
    public UnityEvent<int, int> onCollected;

    public bool IsRunning => running;
    /// <summary>Seconds since recording started.</summary>
    public double TrialTime => running ? Time.unscaledTimeAsDouble - startTime : 0;
    public string OutputFolder => Path.Combine(Application.persistentDataPath, folderName);

    static readonly CultureInfo C = CultureInfo.InvariantCulture;

    InputAction eyePosition, eyeRotation, eyeTracked;
    StreamWriter samples, events;
    readonly StringBuilder row = new StringBuilder(512);
    string basePath, startStamp;
    bool running;
    double startTime, lastFlush;
    long frameIndex;

    // Movement state
    Vector3 lastHeadPos;
    float distance;
    Vector2Int currentTile, previousTile;
    bool hasTile;
    readonly HashSet<Vector2Int> visited = new HashSet<Vector2Int>();
    int tileEntries, revisits, deadEnds, offPathEntries, decisions, correctDecisions, lockedGoalVisits;
    long eyeValidSamples, totalSamples;

    // Collectible state
    readonly HashSet<string> seenCollectibles = new HashSet<string>();
    double timeAllCollected;

    // What a collider is logged as, looked up once per collider: GetComponentInParent, the collider's name and the
    // category text were made again every frame. The strings written are the same.
    readonly Dictionary<Collider, (GazeTarget target, string id, string category)> hitNames =
        new Dictionary<Collider, (GazeTarget target, string id, string category)>();
    readonly Dictionary<TileType, string> tileNames = new Dictionary<TileType, string>();

    // ------------------------------------------------------------------

    void Awake()
    {
        if (Instance != null && Instance != this)
            Debug.LogError($"StudyLogger: there is more than one StudyLogger in the scene ('{Instance.name}' and '{name}'). " +
                           "Each run would be recorded twice. Remove the extra one.", this);
        Instance = this;
        eyePosition = new InputAction("EyeGazePosition", InputActionType.Value, "<EyeGaze>/pose/position", expectedControlType: "Vector3");
        eyeRotation = new InputAction("EyeGazeRotation", InputActionType.Value, "<EyeGaze>/pose/rotation", expectedControlType: "Quaternion");
        eyeTracked = new InputAction("EyeGazeTracked", InputActionType.PassThrough, "<EyeGaze>/pose/isTracked", expectedControlType: "Button");
    }

    void OnEnable()
    {
        eyePosition.Enable();
        eyeRotation.Enable();
        eyeTracked.Enable();
    }

    void OnDisable()
    {
        if (running) EndTrial("aborted");
        eyePosition.Disable();
        eyeRotation.Disable();
        eyeTracked.Disable();
    }

    void OnApplicationQuit()
    {
        if (running) EndTrial("aborted");
    }

    void Start()
    {
        if (hmdCamera == null) hmdCamera = Camera.main;
        if (maze == null) maze = FindAnyObjectByType<MazeCityGenerator>();
        if (timer == null) timer = GetComponent<MazeTimer>();
        if (startOnPlay) StartTrial();
    }

    void Update()
    {
        // Experimenter controls on the PC keyboard (Enter / Backspace so they don't clash with WASD)
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.enterKey.wasPressedThisFrame && !running) StartTrial();
            if (kb.backspaceKey.wasPressedThisFrame && running) EndTrial("ended_by_experimenter");
        }
    }

    void LateUpdate() // after movement, so the logged pose matches the rendered frame
    {
        if (!running) return;

        double t = Time.unscaledTimeAsDouble - startTime;
        Sample(t);
        if (!running) return;

        if (timeLimitSeconds > 0 && t >= timeLimitSeconds) { EndTrial("time_limit"); return; }

        if (Time.unscaledTimeAsDouble - lastFlush > 2.0) // limits data loss if the app crashes
        {
            samples.Flush();
            events.Flush();
            lastFlush = Time.unscaledTimeAsDouble;
        }
    }

    // ------------------------------------------------------------------
    // Trial control
    // ------------------------------------------------------------------

    public void StartTrial()
    {
        if (running) return;
        if (hmdCamera == null) { Debug.LogError("StudyLogger: no HMD camera assigned."); return; }

        // One folder per participant: MazeStudyData/P03/P03_untimed_A_t1_....csv
        string participantFolder = Path.Combine(OutputFolder, Safe(participantId));
        Directory.CreateDirectory(participantFolder);
        startStamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", C);
        basePath = Path.Combine(participantFolder, $"{Safe(participantId)}_{Safe(condition)}_{Safe(mazeLabel)}_t{trialNumber}_{startStamp}");

        samples = new StreamWriter(basePath + "_samples.csv", false, new UTF8Encoding(false), 1 << 16);
        events = new StreamWriter(basePath + "_events.csv", false, new UTF8Encoding(false), 1 << 12);

        samples.WriteLine(
            "time_s,frame,dt_s," +
            "head_x,head_y,head_z,head_qx,head_qy,head_qz,head_qw,head_fwd_x,head_fwd_y,head_fwd_z," +
            "speed_ms,distance_m,tile_x,tile_z,tile_type,collected,time_remaining_s," +
            "gaze_source,eye_valid,gaze_origin_x,gaze_origin_y,gaze_origin_z,gaze_dir_x,gaze_dir_y,gaze_dir_z," +
            "hit_id,hit_category,hit_x,hit_y,hit_z,hit_dist,hit_tile_x,hit_tile_z");
        events.WriteLine("time_s,event,tile_x,tile_z,tile_type,on_shortest_path,steps_to_next_target,detail");

        if (maze != null)
        {
            maze.ResetCollectibles();
            maze.WriteLayoutCsv(basePath + "_layout.csv");
        }
        WriteSessionInfo();

        // Reset counters
        frameIndex = 0; distance = 0; hasTile = false;
        visited.Clear();
        seenCollectibles.Clear();
        hitNames.Clear();   // a new run has a new city
        tileEntries = revisits = deadEnds = offPathEntries = decisions = correctDecisions = lockedGoalVisits = 0;
        eyeValidSamples = totalSamples = 0;
        timeAllCollected = -1;
        lastHeadPos = hmdCamera.transform.position;
        startTime = lastFlush = Time.unscaledTimeAsDouble;
        running = true;

        LogEvent(0, "trial_start", new Vector2Int(-1, -1), "");
        Debug.Log($"StudyLogger: recording to {basePath}_*.csv");
        if (timer != null) timer.TrialStarted();
        onTrialStarted?.Invoke();
    }

    public void EndTrial(string reason)
    {
        if (!running) return;
        running = false;

        double t = Time.unscaledTimeAsDouble - startTime;
        LogEvent(t, "trial_end", hasTile ? currentTile : new Vector2Int(-1, -1), reason);

        samples.Flush(); samples.Dispose(); samples = null;
        events.Flush(); events.Dispose(); events = null;

        WriteSummary(t, reason);
        if (timer != null) timer.TrialEnded();
        Debug.Log($"StudyLogger: trial ended ({reason}) after {t:0.0} s. Files in {OutputFolder}");
        onTrialEnded?.Invoke();
    }

    // ------------------------------------------------------------------
    // Per-frame sample
    // ------------------------------------------------------------------

    void Sample(double t)
    {
        Transform head = hmdCamera.transform;
        Vector3 headWorld = head.position;

        // Movement (horizontal only, so head bobbing doesn't add distance)
        float dt = Time.unscaledDeltaTime;
        Vector3 delta = headWorld - lastHeadPos; delta.y = 0;
        float step = delta.magnitude;
        distance += step;
        float speed = dt > 0 ? step / dt : 0;
        lastHeadPos = headWorld;

        // Collecting (before tile tracking, so the goal unlocks in the same frame if needed)
        CheckCollectibles(headWorld, t);

        // Tile tracking (only counts road tiles; standing on a sidewalk keeps the last road tile)
        Vector2Int rawTile = maze != null ? maze.WorldToTile(headWorld) : new Vector2Int(-1, -1);
        if (maze != null && maze.IsOpen(rawTile.x, rawTile.y) && (!hasTile || rawTile != currentTile))
            EnterTile(rawTile, t);
        if (!running) return; // the goal was reached in EnterTile and the files are closed

        // Gaze ray
        bool eyeValid = GetGazeRay(out Vector3 gazeOrigin, out Vector3 gazeDir);
        totalSamples++;
        if (eyeValid) eyeValidSamples++;

        string hitId = "none", hitCat = "Sky";
        Vector3 hitPoint = Vector3.zero;
        float hitDist = -1f;
        Vector2Int hitTile = new Vector2Int(-1, -1);
        if (Physics.Raycast(gazeOrigin, gazeDir, out RaycastHit hit, maxGazeDistance, gazeLayers, QueryTriggerInteraction.Collide))
        {
            if (!hitNames.TryGetValue(hit.collider, out var named))
            {
                var found = hit.collider.GetComponentInParent<GazeTarget>();
                named = (found, found != null ? found.targetId : hit.collider.name.Replace(',', '_'),
                         found != null ? found.category.ToString() : "Other");
                hitNames[hit.collider] = named;
            }
            var gt = named.target;
            hitId = named.id;
            hitCat = named.category;
            hitPoint = hit.point;
            hitDist = hit.distance;
            if (maze != null) hitTile = maze.WorldToTile(hit.point);

            // First time the gaze lands on a collectible
            if (gt != null && gt.category == AOICategory.Collectible && seenCollectibles.Add(gt.targetId))
                LogEvent(t, "collectible_first_seen", gt.tile, $"{gt.targetId} {hitDist.ToString("0.0", C)}m");
        }

        // Convert to maze coordinates
        Transform m = maze != null ? maze.transform : null;
        Vector3 hp = ToMaze(m, headWorld);
        Quaternion hq = m != null ? Quaternion.Inverse(m.rotation) * head.rotation : head.rotation;
        Vector3 hf = DirToMaze(m, head.forward);
        Vector3 go = ToMaze(m, gazeOrigin);
        Vector3 gd = DirToMaze(m, gazeDir);
        Vector3 hpt = hitDist >= 0 ? ToMaze(m, hitPoint) : Vector3.zero;

        row.Clear();
        row.Append(t.ToString("0.0000", C)).Append(',').Append(frameIndex++).Append(',').Append(F(dt)).Append(',');
        V(hp); row.Append(F(hq.x)).Append(',').Append(F(hq.y)).Append(',').Append(F(hq.z)).Append(',').Append(F(hq.w)).Append(','); V(hf);
        row.Append(F(speed)).Append(',').Append(F(distance)).Append(',');
        if (hasTile) row.Append(currentTile.x).Append(',').Append(currentTile.y).Append(',').Append(TileName(maze.GetTileType(currentTile))).Append(',');
        else row.Append("-1,-1,None,");
        row.Append(maze != null ? maze.CollectedCount : 0).Append(',');
        if (timer != null && timer.IsCountdown) row.Append(F(timer.Remaining));
        row.Append(',');
        row.Append(eyeValid ? "eye" : "head").Append(',').Append(eyeValid ? 1 : 0).Append(',');
        V(go); V(gd);
        row.Append(hitId).Append(',').Append(hitCat).Append(',');
        if (hitDist >= 0) { V(hpt); row.Append(F(hitDist)).Append(','); }
        else row.Append(",,,,");
        row.Append(hitTile.x).Append(',').Append(hitTile.y);
        samples.WriteLine(row.ToString());
    }

    /// <summary>
    /// Current gaze ray in world space. Returns true if it comes from the eye tracker,
    /// false if it fell back to the head direction. Works whether or not a trial is running.
    /// </summary>
    public bool GetGazeRay(out Vector3 origin, out Vector3 direction)
    {
        Transform head = hmdCamera.transform;
        origin = head.position;
        direction = head.forward;
        if (!useEyeTracking || eyeTracked.ReadValue<float>() <= 0.5f) return false;

        Vector3 p = eyePosition.ReadValue<Vector3>();
        Quaternion r = eyeRotation.ReadValue<Quaternion>();
        if (Mathf.Abs(r.x) + Mathf.Abs(r.y) + Mathf.Abs(r.z) + Mathf.Abs(r.w) <= 0.5f) return false;

        // Eye gaze pose is in XR tracking space = the camera's parent (Camera Offset)
        Transform space = head.parent;
        origin = space != null ? space.TransformPoint(p) : p;
        direction = (space != null ? space.rotation * r : r) * Vector3.forward;
        return true;
    }

    void CheckCollectibles(Vector3 headWorld, double t)
    {
        if (maze == null) return;
        var all = maze.Collectibles;
        for (int i = 0; i < all.Count; i++)   // (a foreach over the interface made an enumerator every frame)
        {
            var c = all[i];
            if (c == null || c.collected) continue;
            Vector3 d = c.transform.position - headWorld; d.y = 0;
            if (d.magnitude > collectRadius) continue;

            maze.Collect(c);
            int n = maze.CollectedCount, total = maze.CollectibleTotal;
            LogEvent(t, "collectible_collected", c.tile, $"{c.id} {n}/{total}");
            if (timer != null) timer.CollectibleCollected(n, total);
            else Debug.LogWarning("StudyLogger: coin collected but no MazeTimer is linked, so no time bonus.");
            onCollected?.Invoke(n, total);

            if (n == total)
            {
                timeAllCollected = t;
                LogEvent(t, "goal_unlocked", c.tile, "");
            }
        }
    }

    void EnterTile(Vector2Int tile, double t)
    {
        bool first = !hasTile;
        previousTile = currentTile;
        currentTile = tile;
        hasTile = true;
        tileEntries++;

        TileType type = maze.GetTileType(tile);
        bool revisit = !visited.Add(tile);
        if (revisit) revisits++;
        bool onPath = maze.IsOnShortestPath(tile);
        if (!onPath) offPathEntries++;

        LogEvent(t, "tile_enter", tile, revisit ? "revisit" : "first_visit");

        // Route choice: which way did they leave an intersection (or the start)?
        // "Toward target" = closer to the nearest collectible still to get (or to the exit once all are collected).
        if (!first)
        {
            TileType prevType = maze.GetTileType(previousTile);
            if (prevType == TileType.Intersection || prevType == TileType.Start)
            {
                decisions++;
                bool correct = maze.DistanceToNextTarget(tile) < maze.DistanceToNextTarget(previousTile);
                if (correct) correctDecisions++;
                string dir = DirectionName(tile - previousTile);
                LogEvent(t, "decision", previousTile, $"{dir}_{(correct ? "toward_target" : "away_from_target")}");
            }
        }

        if (type == TileType.DeadEnd) { deadEnds++; LogEvent(t, "dead_end", tile, revisit ? "revisit" : "first_visit"); }
        if (type == TileType.Goal)
        {
            if (maze.AllCollected)
            {
                LogEvent(t, "goal_reached", tile, "");
                if (maze.Goal != null) maze.Goal.Reached();
                EndTrial("goal_reached");
            }
            else
            {
                lockedGoalVisits++;
                LogEvent(t, "goal_visited_locked", tile, $"{maze.CollectedCount}/{maze.CollectibleTotal}");
            }
        }
    }

    // ------------------------------------------------------------------
    // Output helpers
    // ------------------------------------------------------------------

    /// <summary>Lets other scripts (e.g. MazeTimer) add an event at the current time and tile.</summary>
    public void LogCustomEvent(string name, string detail)
    {
        if (!running) return;
        LogEvent(TrialTime, name, hasTile ? currentTile : new Vector2Int(-1, -1), detail);
    }

    void LogEvent(double t, string name, Vector2Int tile, string detail)
    {
        if (events == null) return;
        bool valid = maze != null && tile.x >= 0;
        events.WriteLine(string.Join(",",
            t.ToString("0.0000", C), name, tile.x.ToString(C), tile.y.ToString(C),
            valid ? maze.GetTileType(tile).ToString() : "None",
            valid ? (maze.IsOnShortestPath(tile) ? "1" : "0") : "",
            valid ? maze.DistanceToNextTarget(tile).ToString(C) : "",
            detail.Replace(',', ';')));
    }

    void WriteSessionInfo()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"participant: {participantId}");
        sb.AppendLine($"condition: {condition}");
        sb.AppendLine($"maze_label: {mazeLabel}");
        sb.AppendLine($"trial: {trialNumber}");
        sb.AppendLine($"start_local: {DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", C)}");
        sb.AppendLine($"start_utc: {DateTime.UtcNow.ToString("o", C)}");
        sb.AppendLine($"unity_version: {Application.unityVersion}");
        sb.AppendLine($"app_version: {Application.version}");
        sb.AppendLine($"device_model: {SystemInfo.deviceModel}");
        sb.AppendLine($"xr_device: {UnityEngine.XR.XRSettings.loadedDeviceName}");
        sb.AppendLine($"mode: {(DesktopTestController.IsHeadsetRunning() && !DesktopTestController.DesktopActive ? "vr" : "desktop_test")}");
        sb.AppendLine($"eye_tracking_requested: {useEyeTracking}");
        sb.AppendLine($"collect_radius_m: {collectRadius.ToString(C)}");
        if (timer != null)
        {
            sb.AppendLine($"timer_mode: {timer.mode}");
            sb.AppendLine($"timer_start_s: {timer.startSeconds.ToString(C)}");
            sb.AppendLine($"timer_bonus_s: {timer.bonusPerCollectible.ToString(C)}");
            sb.AppendLine($"timer_max_s: {timer.maxSeconds.ToString(C)}");
            sb.AppendLine($"timer_warning_s: {timer.warningSeconds.ToString(C)}");
            sb.AppendLine($"timer_personal_basis_untimed_s: {timer.personalBasisSeconds.ToString(C)}");
            sb.AppendLine($"comparison_shown: {timer.ComparisonActive}");
            sb.AppendLine($"comparison_reference_finish_s: {timer.ReferenceFinish.ToString("0.0", C)}");
        }
        if (maze != null)
        {
            sb.AppendLine($"maze_seed: {maze.seed}");
            sb.AppendLine($"maze_cells: {maze.width}x{maze.depth}");
            sb.AppendLine($"maze_grid_tiles: {maze.GridWidth}x{maze.GridDepth}");
            sb.AppendLine($"realistic_scale: {maze.realisticScale}");
            sb.AppendLine($"tile_size_m: {maze.tileSize.ToString(C)}");
            if (maze.realisticScale)
            {
                sb.AppendLine($"street_types_m: {maze.StreetClassSummary}");
                sb.AppendLine($"street_lines: {maze.StreetLinesSummary}");
                sb.AppendLine($"building_depth_m: {maze.buildingDepth.ToString(C)}");
                if (maze.blockSizes != null && maze.blockSizes.Length > 0)
                    sb.AppendLine($"block_sizes_m: {string.Join("/", Array.ConvertAll(maze.blockSizes, v => v.ToString(C)))}");
            }
            sb.AppendLine($"irregular_shape: {maze.irregularShape}");
            sb.AppendLine($"shape_fill: {maze.shapeFill.ToString(C)}");
            sb.AppendLine($"city_crossings: {maze.ActiveCrossings}");
            sb.AppendLine($"exit_tile: {maze.GoalTile.x},{maze.GoalTile.y}");
            sb.AppendLine($"loop_chance: {maze.loopChance.ToString(C)}");
            sb.AppendLine($"landmarks: {maze.landmarkCount}");
            sb.AppendLine($"collectibles: {maze.CollectibleTotal}");
            sb.AppendLine($"collectible_placement: {maze.collectiblePlacement}");
            var tiles = new List<string>();
            foreach (var c in maze.Collectibles) tiles.Add($"{c.id}@{c.tile.x}:{c.tile.y}");
            sb.AppendLine($"collectible_tiles: {string.Join(" ", tiles)}");
            sb.AppendLine($"collectibles_animated: {maze.animateCollectibles}");
            sb.AppendLine($"shortest_path_m: {maze.ShortestPathMetres.ToString(C)}");
            sb.AppendLine($"optimal_route_m: {maze.OptimalRouteMetres.ToString(C)}");
            sb.AppendLine($"optimal_route_exact: {maze.OptimalRouteExact}");
        }
        File.WriteAllText(basePath + "_session.txt", sb.ToString(), new UTF8Encoding(false));
    }

    void WriteSummary(double duration, string reason)
    {
        string path = Path.Combine(OutputFolder, "summary.csv");
        bool newFile = !File.Exists(path);
        float optimal = maze != null ? maze.OptimalRouteMetres : 0;
        bool countdown = timer != null && timer.IsCountdown;
        using (var w = new StreamWriter(path, true, new UTF8Encoding(false)))
        {
            if (newFile)
                w.WriteLine("participant,condition,maze,trial,maze_seed,timer_mode,start,end_reason,duration_s,distance_m,optimal_route_m,path_efficiency," +
                            "time_remaining_end_s,min_time_remaining_s,time_bonus_total_s," +
                            "collectibles_collected,collectibles_total,time_all_collected_s,locked_goal_visits," +
                            "tile_entries,unique_tiles,revisits,dead_end_entries,off_shortest_path_entries," +
                            "decisions,decisions_toward_target,eye_valid_pct");
            w.WriteLine(string.Join(",",
                Safe(participantId), Safe(condition), Safe(mazeLabel), trialNumber.ToString(C),
                (maze != null ? maze.seed : -1).ToString(C), timer != null ? timer.mode.ToString() : "None",
                startStamp, reason,
                duration.ToString("0.00", C), distance.ToString("0.00", C), optimal.ToString("0.00", C),
                (distance > 0 ? optimal / distance : 0).ToString("0.000", C),
                countdown ? timer.Remaining.ToString("0.00", C) : "",
                countdown ? timer.MinRemaining.ToString("0.00", C) : "",
                countdown ? timer.TotalBonus.ToString("0.00", C) : "",
                (maze != null ? maze.CollectedCount : 0).ToString(C), (maze != null ? maze.CollectibleTotal : 0).ToString(C),
                timeAllCollected >= 0 ? timeAllCollected.ToString("0.00", C) : "",
                lockedGoalVisits.ToString(C),
                tileEntries.ToString(C), visited.Count.ToString(C), revisits.ToString(C), deadEnds.ToString(C),
                offPathEntries.ToString(C), decisions.ToString(C), correctDecisions.ToString(C),
                (totalSamples > 0 ? 100.0 * eyeValidSamples / totalSamples : 0).ToString("0.0", C)));
        }
    }

    // The name of a tile type as Append(object) wrote it, made once per type
    string TileName(TileType type)
    {
        if (!tileNames.TryGetValue(type, out string name))
        {
            name = type.ToString();
            tileNames[type] = name;
        }
        return name;
    }

    static string F(float v) => v.ToString("0.#####", C);
    void V(Vector3 v) => row.Append(F(v.x)).Append(',').Append(F(v.y)).Append(',').Append(F(v.z)).Append(',');
    static Vector3 ToMaze(Transform m, Vector3 world) => m != null ? m.InverseTransformPoint(world) : world;
    static Vector3 DirToMaze(Transform m, Vector3 dir) => m != null ? m.InverseTransformDirection(dir) : dir;
    static string Safe(string s) => string.IsNullOrEmpty(s) ? "NA" : s.Replace(',', '_').Replace(' ', '_');

    static string DirectionName(Vector2Int d)
    {
        if (d.x > 0) return "east";
        if (d.x < 0) return "west";
        if (d.y > 0) return "north";
        return "south";
    }
}
