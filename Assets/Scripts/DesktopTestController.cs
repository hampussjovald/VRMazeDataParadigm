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
/// Movement is direct, as in the first version: full speed the moment a key goes down,
/// and a stop the moment it is released. No acceleration, no sliding.
///
/// Controls:
///   WASD / arrow keys = walk, mouse = look, Esc = free the cursor, click = capture it again.
///   Left Shift        = slow walk (hold)
///   C or Left Ctrl    = crouch (hold)
///   Right mouse or Z  = zoom (hold), scroll wheel while zooming = more / less zoom
///   N                 = toggle no-clip: fly through everything. Space / E = up, C / Q / Left Ctrl = down, Shift = fast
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

    [Header("Test aids: slow walk, crouch, zoom, no-clip")]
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

    [Header("No-clip (toggle with N)")]
    public float noClipSpeed = 6f;
    public float noClipFastMultiplier = 3f;

    const float StandHeight = 1.8f;

    CharacterController cc;
    float yaw, pitch, verticalVelocity;
    float baseFov;
    float crouchT; // 0 = standing, 1 = fully crouched
    bool noClip;
    GUIStyle hintStyle;

    public bool NoClipActive => noClip;
    bool active;

    /// <summary>
    /// True if an XR headset is actually rendering. More reliable with OpenXR than XRSettings.isDeviceActive.
    /// </summary>
    public static bool IsHeadsetRunning()
    {
        var displays = new List<XRDisplaySubsystem>();
        SubsystemManager.GetSubsystems(displays);
        foreach (var d in displays)
            if (d.running) return true;
        return false;
    }

    IEnumerator Start()
    {
        DesktopActive = false;
        if (mode == Mode.NeverDesktop) { enabled = false; yield break; }

        if (mode == Mode.Auto)
        {
            // Give OpenXR a moment to start before deciding
            float waited = 0f;
            while (waited < headsetWaitSeconds)
            {
                if (IsHeadsetRunning())
                {
                    Debug.Log("DesktopTestController: headset detected, using VR controls.");
                    enabled = false;
                    yield break;
                }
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
        if (!active) return;
        var kb = Keyboard.current;
        var mouse = Mouse.current;
        if (kb == null || mouse == null) return;
        float dt = Time.deltaTime;

        if (kb.escapeKey.wasPressedThisFrame) LockCursor(false);
        if (mouse.leftButton.wasPressedThisFrame) LockCursor(true);

        bool locked = Cursor.lockState == CursorLockMode.Locked;
        bool debug = allowDebugControls;

        // ---- no-clip toggle ----
        if (!debug && noClip) SetNoClip(false); // switched off in the inspector while playing
        if (debug && locked && kb.nKey.wasPressedThisFrame) SetNoClip(!noClip);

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
            pitch = Mathf.Clamp(pitch - d.y, -80f, 80f);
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
        bool wantCrouch = debug && (kb.cKey.isPressed || kb.leftCtrlKey.isPressed);
        if (!wantCrouch && crouchT > 0f && !CanStand()) wantCrouch = true; // low ceiling: stay down
        crouchT = Mathf.MoveTowards(crouchT, wantCrouch ? 1f : 0f, dt / Mathf.Max(0.01f, crouchTransitionTime));
        ApplyCrouchShape();

        // ---- movement: direct, full speed at once and a stop at once ----
        float maxSpeed = walkSpeed * Mathf.Lerp(1f, crouchSpeedFactor, crouchT);
        if (debug && kb.leftShiftKey.isPressed) maxSpeed *= slowWalkFactor;
        Vector3 move = Vector3.ClampMagnitude(transform.right * x + transform.forward * z, 1f) * maxSpeed;

        verticalVelocity = cc.isGrounded ? -1f : verticalVelocity + Physics.gravity.y * dt;
        cc.Move((move + Vector3.up * verticalVelocity) * dt);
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
    }

    void SetNoClip(bool on)
    {
        if (noClip == on) return;
        noClip = on;
        verticalVelocity = 0f;

        if (on)
        {
            crouchT = 0f;
            ApplyCrouchShape();
            cc.enabled = false; // nothing blocks us now
        }
        else
        {
            // Put the feet on whatever is directly below, then hand control back to the collider
            Vector3 p = transform.position;
            if (Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out var hit, 500f, ~0, QueryTriggerInteraction.Ignore))
                p.y = hit.point.y + 0.02f;
            else
                p.y = 0.02f;
            transform.position = p;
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
        if (!noClip) return;
        if (hintStyle == null)
            hintStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
        GUI.Label(new Rect(12, 10, 500, 28), "NO-CLIP   (N to exit)", hintStyle);
    }

    void OnDisable()
    {
        if (active) DesktopActive = false;
    }

    static void LockCursor(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }
}
