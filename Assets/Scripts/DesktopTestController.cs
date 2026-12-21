using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

/// <summary>
/// Lets you walk the maze with keyboard + mouse when no VR headset is running.
/// Put it on the XR Origin (XR Rig). With Mode = Auto it waits a moment after Play starts,
/// checks whether a headset is actually rendering, and switches itself off if one is.
///
/// Normal study movement starts and stops immediately. Debug mode adds ground
/// acceleration, jumping and controlled air strafing.
///
/// Controls:
///   WASD / arrow keys = walk, mouse = look, Esc = free the cursor, click = capture it again.
///   O + P             = toggle debug mode, required for all controls below
///   Space             = jump (hold to auto-bhop)
///   N / M             = toggle minimap / full map
///   V                 = toggle uncollected coins and exit through walls
///   Left Shift        = slow walk (hold)
///   C or Left Ctrl    = crouch (hold)
///   Right mouse or Z  = zoom (hold), scroll wheel while zooming = more / less zoom
///   B                 = toggle no-clip: fly through everything. Space / E = up, C / Q / Left Ctrl = down, Shift = fast
///
/// Slow walk, crouch, zoom and no-clip are test aids. Untick "Allow Debug Controls" when you collect real
/// study data, so every participant moves exactly the same way.
/// Gaze is logged as head direction (the centre of the screen), marked "head" in the data.
/// </summary>
[DefaultExecutionOrder(-50)] // move before StudyLogger records the frame
[RequireComponent(typeof(CharacterController))]
public class DesktopTestController : MonoBehaviour
{
    public enum Mode { Auto, AlwaysDesktop, NeverDesktop }

    [Tooltip("Auto: desktop controls only if no headset is running. AlwaysDesktop: force keyboard + mouse. NeverDesktop: always VR.")]
    public Mode mode = Mode.Auto;
    public Camera playerCamera;
    public float eyeHeight = 1.7f;
    [Tooltip("Top walking speed in m/s. Keep this the same as the VR move speed so test data looks like real data.")]
    public float walkSpeed = 1.5f;
    public float mouseSensitivity = 0.1f;
    [Tooltip("How long to wait for a headset to start before falling back to desktop controls.")]
    public float headsetWaitSeconds = 2f;

    /// <summary>True when desktop controls are in use (no headset).</summary>
    public static bool DesktopActive { get; private set; }

    public static bool DebugActive { get; private set; }

    [Header("O + P debug controls")]
    [Tooltip("Master switch. Turn OFF for real participants.")]
    public bool allowDebugControls = true;
    [Tooltip("Speed multiplier while holding Left Shift (CS: 130 / 250).")]
    [Range(0.1f, 1f)] public float slowWalkFactor = 0.52f;

    [Header("Crouch (hold C or Left Ctrl)")]
    public float crouchEyeHeight = 1.22f;
    [Tooltip("Height of the collision capsule while crouched.")]
    public float crouchColliderHeight = 1.35f;
    [Tooltip("Speed multiplier while crouched (CS: 85 / 250).")]
    [Range(0.1f, 1f)] public float crouchSpeedFactor = 0.34f;
    [Tooltip("Seconds to go from standing to crouched.")]
    public float crouchTransitionTime = 0.2f;

    [Header("Zoom (hold right mouse button or Z)")]
    [Tooltip("Field of view while zoomed. The scroll wheel changes it while you hold zoom.")]
    public float zoomFov = 25f;
    public float minZoomFov = 6f;
    public float maxZoomFov = 60f;
    public float zoomSmoothing = 12f;

    [Header("No-clip (toggle with B)")]
    public float noClipSpeed = 6f;
    public float noClipFastMultiplier = 3f;

    [Header("Debug movement (metres and seconds)")]
    [Min(0.1f)] public float debugRunSpeed = 6.1f;
    [Min(0.1f)] public float debugGravity = 20f;
    [Min(0)] public float jumpSpeed = 7.1f;

    const float StandHeight = 1.8f;

    CharacterController cc;
    float yaw, pitch, verticalVelocity;
    float baseFov;
    float crouchT; // 0 = standing, 1 = fully crouched
    bool noClip;
    Vector3 clearPosition, momentum;
    static readonly List<XRDisplaySubsystem> displays = new List<XRDisplaySubsystem>();
    GUIStyle hintStyle;
    InputAction debugChord;
    bool chordHeld;

    public bool NoClipActive => noClip;
    bool active;

    void OnEnable()
    {
        // Evaluate both keys at the instant either changes. A short overlapping
        // chord may start and finish between two rendered frames.
        debugChord = new InputAction("Debug chord", InputActionType.PassThrough);
        debugChord.AddBinding("<Keyboard>/o");
        debugChord.AddBinding("<Keyboard>/p");
        debugChord.performed += OnChordChanged;
        debugChord.Enable();
    }

    void OnChordChanged(InputAction.CallbackContext context)
    {
        var keyboard = (Keyboard)context.control.device;
        bool both = keyboard.oKey.isPressed && keyboard.pKey.isPressed;
        if (both && !chordHeld && allowDebugControls)
        {
            DebugActive = !DebugActive;
            Debug.Log("DesktopTestController: debug controls " + (DebugActive ? "ON" : "OFF"));
        }
        chordHeld = both;
    }

    /// <summary>
    /// True if an XR headset is actually rendering. More reliable with OpenXR than XRSettings.isDeviceActive.
    /// </summary>
    public static bool IsHeadsetRunning()
    {
        SubsystemManager.GetSubsystems(displays);
        foreach (var d in displays)
            if (d.running) return true;
        return false;
    }

    IEnumerator Start()
    {
        DesktopActive = DebugActive = false;
        if (mode == Mode.NeverDesktop) yield break;

        if (mode == Mode.Auto)
        {
            // Give OpenXR a moment to start before deciding
            float waited = 0f;
            while (waited < headsetWaitSeconds)
            {
                if (IsHeadsetRunning())
                {
                    Debug.Log("DesktopTestController: headset detected, using VR controls.");
                    yield break;
                }
                // No XR provider to wait for on a desktop-only run.
                if (displays.Count == 0 && !XRSettings.enabled) break;
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        Activate();
    }

    void Activate()
    {
        if (playerCamera == null) playerCamera = Camera.main;
        cc = GetComponent<CharacterController>();
        cc.height = StandHeight;
        cc.radius = 0.3f;
        cc.center = new Vector3(0f, StandHeight * 0.5f, 0f);
        cc.stepOffset = 0.34f;   // Source step height (18 units)
        cc.minMoveDistance = 0f; // otherwise the last centimetres of a stop get swallowed

        // The XR rig ships with its own locomotion: gravity, move and turn providers, and a body transformer that
        // rewrites the character controller every frame. They fight this script over the rig's position and capsule
        // (you got lifted while walking and no-clip could not go up), so switch them off for desktop play.
        foreach (var b in GetComponentsInChildren<Behaviour>(true))
        {
            if (b == null || b == this) continue;
            var type = b.GetType();
            string ns = type.Namespace ?? "";
            if (ns.Contains("Locomotion") || type.Name == "XRBodyTransformer" || type.Name == "CharacterControllerDriver")
                b.enabled = false;
        }

        // Stop XR tracking components from overwriting the camera pose
        foreach (var b in playerCamera.GetComponents<Behaviour>())
            if (b.GetType().Name.Contains("TrackedPoseDriver")) b.enabled = false;

        // Make sure the scene skybox is actually drawn (XR rigs sometimes ship with a solid colour background)
        playerCamera.clearFlags = CameraClearFlags.Skybox;
        baseFov = playerCamera.fieldOfView;

        yaw = transform.eulerAngles.y; // keep the facing direction the maze gave us
        LockCursor(true);
        active = true;
        DesktopActive = true;
        Debug.Log("DesktopTestController: no headset found, using keyboard + mouse.");
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (!allowDebugControls) DebugActive = false;
        if (!active) return;
        bool debug = DebugActive;
        if (!debug)
        {
            if (noClip) SetNoClip(false);
            momentum = Vector3.zero;
        }
        var mouse = Mouse.current;
        if (kb == null || mouse == null) return;
        float dt = Time.deltaTime;

        if (kb.escapeKey.wasPressedThisFrame) LockCursor(false);
        if (mouse.leftButton.wasPressedThisFrame) LockCursor(true);

        bool locked = Cursor.lockState == CursorLockMode.Locked;

        // ---- no-clip toggle ----
        if (debug && locked && kb.bKey.wasPressedThisFrame) SetNoClip(!noClip);

        // ---- zoom ----
        bool zooming = debug && locked && (mouse.rightButton.isPressed || kb.zKey.isPressed);
        if (zooming)
        {
            float scroll = mouse.scroll.ReadValue().y;
            if (scroll > 0.01f) zoomFov = Mathf.Clamp(zoomFov * 0.85f, minZoomFov, maxZoomFov);
            else if (scroll < -0.01f) zoomFov = Mathf.Clamp(zoomFov / 0.85f, minZoomFov, maxZoomFov);
        }
        float targetFov = zooming ? zoomFov : baseFov;
        playerCamera.fieldOfView = Mathf.Lerp(playerCamera.fieldOfView, targetFov,
            1f - Mathf.Exp(-zoomSmoothing * dt));
        float fovScale = baseFov > 0f ? playerCamera.fieldOfView / baseFov : 1f; // slower look when zoomed in

        // ---- look ----
        if (locked)
        {
            Vector2 d = mouse.delta.ReadValue() * mouseSensitivity * fovScale;
            yaw += d.x;
            pitch = Mathf.Clamp(pitch - d.y, -90f, 90f);
        }
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);

        float x = (kb.dKey.isPressed || kb.rightArrowKey.isPressed ? 1 : 0) - (kb.aKey.isPressed || kb.leftArrowKey.isPressed ? 1 : 0);
        float z = (kb.wKey.isPressed || kb.upArrowKey.isPressed ? 1 : 0) - (kb.sKey.isPressed || kb.downArrowKey.isPressed ? 1 : 0);

        if (noClip)
        {
            NoClipMove(kb, x, z);
            return;
        }

        // ---- crouch ----
        bool grounded = cc.isGrounded && verticalVelocity <= 0f;
        bool wantCrouch = debug && (kb.cKey.isPressed || kb.leftCtrlKey.isPressed);
        if (!wantCrouch && crouchT > 0f && !CanStand()) wantCrouch = true; // low ceiling: stay down
        crouchT = Mathf.MoveTowards(crouchT, wantCrouch ? 1f : 0f, dt / Mathf.Max(0.01f, crouchTransitionTime));
        ApplyCrouchShape();

        Vector3 wish = Vector3.ClampMagnitude(transform.right * x + transform.forward * z, 1f);
        float speedScale = Mathf.Lerp(1f, crouchSpeedFactor, crouchT);
        if (!debug)
        {
            verticalVelocity = grounded ? -1f : verticalVelocity + Physics.gravity.y * dt;
            MoveCapsule(wish * (walkSpeed * speedScale), dt);
            return;
        }

        bool jump = locked && (kb.spaceKey.isPressed || kb.spaceKey.wasPressedThisFrame);
        if (kb.leftShiftKey.isPressed) speedScale *= slowWalkFactor;
        // Bound each movement step so jumping and air strafing stay consistent.
        int steps = Mathf.Max(1, Mathf.CeilToInt(dt * 100f));
        float step = dt / steps;
        for (int i = 0; i < steps; i++)
        {
            // Catch landings between substeps before ground friction slows the next hop.
            bool takeoff = grounded && jump;
            if (takeoff) verticalVelocity = jumpSpeed;
            else if (grounded) verticalVelocity = -1f;
            bool onGround = grounded && !takeoff;
            momentum = Accelerate(momentum, wish, debugRunSpeed, speedScale, onGround, step);
            bool airborne = !onGround;
            if (airborne) verticalVelocity -= debugGravity * step * 0.5f;
            MoveCapsule(momentum, step);
            grounded = cc.isGrounded && verticalVelocity <= 0f;
            if (airborne && !grounded) verticalVelocity -= debugGravity * step * 0.5f;
        }
    }

    // Only the component along the requested direction limits acceleration.
    // In the air this permits turning into a strafe while preserving speed
    // perpendicular to it.
    static Vector3 Accelerate(Vector3 velocity, Vector3 wish, float speed, float scale, bool grounded, float dt)
    {
        if (grounded)
        {
            float loss = Mathf.Max(2.5f, velocity.magnitude) * 4.5f * dt;
            velocity = Vector3.MoveTowards(velocity, Vector3.zero, loss);
        }
        if (wish.sqrMagnitude < 0.0001f) return velocity;
        float limit = grounded ? speed * scale : 0.76f;
        float room = limit - Vector3.Dot(velocity, wish);
        if (room <= 0f) return velocity;
        float acceleration = 10f * (grounded ? limit : speed);
        return velocity + wish * Mathf.Min(room, acceleration * dt);
    }

    void MoveCapsule(Vector3 horizontal, float dt)
    {
        var flags = cc.Move((horizontal + Vector3.up * verticalVelocity) * dt);
        if ((flags & CollisionFlags.Above) != 0 && verticalVelocity > 0) verticalVelocity = 0;
        if ((flags & CollisionFlags.Below) != 0 && verticalVelocity < 0) verticalVelocity = -1;
    }

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        // Slide along a wall without banking an impulse into it.
        if (!DebugActive || Mathf.Abs(hit.normal.y) > 0.5f) return;
        Vector3 n = new Vector3(hit.normal.x, 0, hit.normal.z).normalized;
        momentum -= Mathf.Min(0, Vector3.Dot(momentum, n)) * n;
    }

    void LateUpdate()
    {
        if (!active) return;
        float eye = Mathf.Lerp(eyeHeight, crouchEyeHeight, crouchT);
        playerCamera.transform.SetPositionAndRotation(
            transform.position + Vector3.up * eye,
            Quaternion.Euler(pitch, yaw, 0f));
    }

    void NoClipMove(Keyboard kb, float x, float z)
    {
        float up = (kb.spaceKey.isPressed || kb.eKey.isPressed ? 1 : 0)
                 - (kb.cKey.isPressed || kb.qKey.isPressed || kb.leftCtrlKey.isPressed ? 1 : 0);

        // fly the way you are looking, pitch included
        Quaternion look = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 dir = look * Vector3.forward * z + look * Vector3.right * x + Vector3.up * up;

        float speed = noClipSpeed * (kb.leftShiftKey.isPressed ? noClipFastMultiplier : 1f);
        transform.position += Vector3.ClampMagnitude(dir, 1f) * speed * Time.deltaTime;
        if (ClearForLanding()) clearPosition = transform.position;
    }

    // Called with our own capsule disabled. Allow the same skin depth as normal walking.
    bool ClearForLanding()
    {
        Vector3 feet = transform.position;
        return !Physics.CheckCapsule(feet + Vector3.up * cc.radius,
            feet + Vector3.up * (StandHeight - cc.radius), cc.radius - cc.skinWidth,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }

    void SetNoClip(bool on)
    {
        if (noClip == on) return;
        noClip = on;
        verticalVelocity = 0f;
        momentum = Vector3.zero;

        if (on)
        {
            clearPosition = transform.position;
            crouchT = 0f;
            ApplyCrouchShape();
            cc.enabled = false; // nothing blocks us now
        }
        else
        {
            if (!ClearForLanding()) transform.position = clearPosition;
            cc.enabled = true;
        }
        Debug.Log("DesktopTestController: no-clip " + (on ? "ON" : "OFF"));
    }

    void ApplyCrouchShape()
    {
        float h = Mathf.Lerp(StandHeight, crouchColliderHeight, crouchT);
        if (Mathf.Approximately(cc.height, h)) return;
        cc.height = h;
        cc.center = new Vector3(0f, h * 0.5f, 0f); // feet stay on the ground
    }

    // Is there room above the head to stand back up?
    bool CanStand()
    {
        float h = cc.height;
        if (h >= StandHeight - 0.01f) return true;
        Vector3 origin = transform.position + Vector3.up * (h - cc.radius);
        float dist = (StandHeight - h) + 0.02f;
        return !Physics.SphereCast(origin, cc.radius * 0.95f, Vector3.up, out _, dist, ~0, QueryTriggerInteraction.Ignore);
    }

    void OnGUI()
    {
        if (!active || !DebugActive || TopDownView.FullMapOpen) return;
        if (hintStyle == null)
            hintStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
        hintStyle.fontSize = Mathf.Clamp(Screen.width / 72, 10, 18);
        GUI.Label(new Rect(12, 10, 1050, 28), noClip
            ? "DEBUG    B  exit noclip    Space / C  up / down    V  coins + exit    N  minimap    M  map    O+P  off"
            : "DEBUG    Space  bhop    Ctrl  crouch    B  noclip    RMB  zoom    V  coins + exit    N  minimap    M  map    O+P  off", hintStyle);
    }

    void OnDisable()
    {
        debugChord?.Dispose();
        debugChord = null;
        chordHeld = false;
        DebugActive = false;
        if (noClip && cc != null) SetNoClip(false);
        if (active)
        {
            DesktopActive = false;
            if (playerCamera != null) playerCamera.fieldOfView = baseFov;
        }
    }

    static void LockCursor(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }
}
