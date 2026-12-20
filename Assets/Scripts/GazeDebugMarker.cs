using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Shows where the participant is looking, for checking eye tracking before and during a session.
///
/// - A dot at the gaze point: GREEN = real eye-tracking data, ORANGE = head direction only.
/// - A status line on the PC screen: gaze source, share of eye data over the last 5 seconds,
///   and the object being looked at.
///
/// By default only the experimenter's PC screen (Game view) shows the dot. A second camera
/// follows the headset for the PC view, and the headset camera skips the dot's layer.
/// Press G to hide/show the dot.
///
/// Quick check: keep your head still and move only your eyes. If the dot moves, eye tracking works.
///
/// Put this on the Maze object (next to StudyLogger). It doesn't affect the logged data.
/// </summary>
public class GazeDebugMarker : MonoBehaviour
{
    public StudyLogger logger;
    public bool showMarker = true;
    [Tooltip("Off = participants don't see the dot; only the PC screen shows it.")]
    public bool showInHeadset = false;
    public bool showStatusText = true;
    [Tooltip("Size of the dot as a viewing angle, so it looks the same size near and far.")]
    public float markerAngleDegrees = 1.2f;
    [Tooltip("An unused layer for the dot. 31 is normally free.")]
    [Range(8, 31)] public int debugLayer = 31;
    public Key toggleKey = Key.G;

    static readonly Color EyeColour = new Color(0.2f, 1f, 0.3f);
    static readonly Color HeadColour = new Color(1f, 0.6f, 0.1f);

    Transform marker;
    Material markerMat;
    Camera spectator;
    Camera hmd;
    bool vrSetupDone;

    // Status
    readonly Queue<(float time, bool eye)> history = new Queue<(float, bool)>();
    int eyeInWindow;
    bool lastEye;
    string lookingAt = "";
    float lookingDist;
    GUIStyle style;

    void Start()
    {
        if (logger == null) logger = GetComponent<StudyLogger>();
        if (logger == null) logger = FindAnyObjectByType<StudyLogger>();
        if (logger == null)
        {
            Debug.LogError($"GazeDebugMarker on '{name}': no StudyLogger found in the scene.", this);
            enabled = false;
            return;
        }
        hmd = logger.hmdCamera != null ? logger.hmdCamera : Camera.main;

        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "GazeDebugDot";
        Destroy(go.GetComponent<Collider>()); // must never block the gaze ray
        go.layer = debugLayer;
        Shader s = Shader.Find("Universal Render Pipeline/Unlit");
        if (s == null) s = Shader.Find("Unlit/Color");
        markerMat = new Material(s);
        var r = go.GetComponent<Renderer>();
        r.sharedMaterial = markerMat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        marker = go.transform;
        go.SetActive(false);
    }

    void Update()
    {
        if (spectator != null) spectator.enabled = DesktopTestController.DebugActive;
        if (!DesktopTestController.DebugActive)
        {
            if (marker != null && marker.gameObject.activeSelf) marker.gameObject.SetActive(false);
            return;
        }
        var kb = Keyboard.current;
        if (kb != null && kb[toggleKey].wasPressedThisFrame) showMarker = !showMarker;

        // Once a headset is running, hide the dot from the headset and add a PC-only view
        if (!vrSetupDone && !showInHeadset && DesktopTestController.IsHeadsetRunning() && !DesktopTestController.DesktopActive)
            SetUpPcOnlyView();
    }

    void LateUpdate()
    {
        if (!DesktopTestController.DebugActive) return;
        if (logger == null || hmd == null || marker == null) return;

        bool eye = logger.GetGazeRay(out Vector3 origin, out Vector3 dir);
        lastEye = eye;

        // Rolling share of eye data over the last 5 seconds
        float now = Time.unscaledTime;
        history.Enqueue((now, eye));
        if (eye) eyeInWindow++;
        while (history.Count > 0 && now - history.Peek().time > 5f)
            if (history.Dequeue().eye) eyeInWindow--;

        // Same raycast rules as the logger
        if (Physics.Raycast(origin, dir, out RaycastHit hit, logger.maxGazeDistance, logger.gazeLayers, QueryTriggerInteraction.Collide))
        {
            var gt = hit.collider.GetComponentInParent<GazeTarget>();
            lookingAt = gt != null ? $"{gt.targetId} ({gt.category})" : hit.collider.name;
            lookingDist = hit.distance;
            marker.position = hit.point;
            float size = 2f * hit.distance * Mathf.Tan(markerAngleDegrees * 0.5f * Mathf.Deg2Rad);
            marker.localScale = Vector3.one * size;
            marker.gameObject.SetActive(showMarker);
        }
        else
        {
            lookingAt = "Sky";
            lookingDist = -1f;
            marker.gameObject.SetActive(false);
        }

        markerMat.color = eye ? EyeColour : HeadColour;

        if (spectator != null)
        {
            spectator.transform.SetPositionAndRotation(hmd.transform.position, hmd.transform.rotation);
        }
    }

    void SetUpPcOnlyView()
    {
        vrSetupDone = true;
#if UNITY_ANDROID && !UNITY_EDITOR
        // Standalone headset build: there is no PC screen, so just hide the dot from the participant
        hmd.cullingMask &= ~(1 << debugLayer);
        showMarker = false;
#else
        hmd.cullingMask &= ~(1 << debugLayer);   // participant doesn't see the dot

        var camGo = new GameObject("PC Spectator Camera");
        spectator = camGo.AddComponent<Camera>();
        spectator.stereoTargetEye = StereoTargetEyeMask.None;   // renders to the PC screen, not the headset
        spectator.depth = hmd.depth + 1;
        spectator.fieldOfView = 70f;
        spectator.nearClipPlane = 0.05f;
        spectator.farClipPlane = hmd.farClipPlane;
        spectator.cullingMask = ~0;                           // sees everything, including the dot
        spectator.clearFlags = hmd.clearFlags;
        spectator.backgroundColor = hmd.backgroundColor;
#endif
    }

    void OnGUI()
    {
        if (!DesktopTestController.DebugActive) return;
        if (!showStatusText || TopDownView.FullMapOpen) return;
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.box)
            {
                fontSize = 18,
                alignment = TextAnchor.UpperLeft,
                richText = true,
                padding = new RectOffset(10, 10, 8, 8)
            };
        }

        float pct = history.Count > 0 ? 100f * eyeInWindow / history.Count : 0f;
        string source = lastEye
            ? "<color=#55ff66><b>EYE TRACKING</b></color>"
            : "<color=#ffa030><b>HEAD ONLY</b></color> (no eye data)";
        string dist = lookingDist >= 0 ? $" — {lookingDist:0.0} m" : "";
        string rec = logger.IsRunning ? "<color=#ff5555>● REC</color>" : "not recording";

        string text =
            $"<b>{logger.participantId}</b> · {logger.condition} · maze {logger.mazeLabel} · run {logger.trialNumber}    {rec}\n" +
            $"Gaze: {source}    eye data last 5 s: {pct:0}%\n" +
            $"Looking at: {lookingAt}{dist}\n" +
            $"<size=13>{toggleKey} = show/hide dot   |   head still + move eyes: the dot should move</size>";

        var saved = GUI.matrix;
        float scale = Mathf.Min(1f, Screen.width / 1100f);
        GUIUtility.ScaleAroundPivot(new Vector2(scale, scale), Vector2.zero);
        GUI.Box(new Rect(10, 44, 720, 112), text, style);
        GUI.matrix = saved;
    }
}
