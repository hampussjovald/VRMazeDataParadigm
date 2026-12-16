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
/// Controls: WASD / arrow keys = walk, mouse = look, Esc = free the cursor, click = capture it again.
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
    [Tooltip("Keep this the same as the VR move speed so test data looks like real data.")]
    public float walkSpeed = 1.5f;
    public float mouseSensitivity = 0.1f;
    [Tooltip("How long to wait for a headset to start before falling back to desktop controls.")]
    public float headsetWaitSeconds = 2f;

    /// <summary>True when desktop controls are in use (no headset).</summary>
    public static bool DesktopActive { get; private set; }

    CharacterController cc;
    float yaw, pitch, verticalVelocity;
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
        cc.height = 1.8f;
        cc.radius = 0.3f;
        cc.center = new Vector3(0f, 0.9f, 0f);

        // Stop XR tracking components from overwriting the camera pose
        foreach (var b in playerCamera.GetComponents<Behaviour>())
            if (b.GetType().Name.Contains("TrackedPoseDriver")) b.enabled = false;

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

        if (kb.escapeKey.wasPressedThisFrame) LockCursor(false);
        if (mouse.leftButton.wasPressedThisFrame) LockCursor(true);

        if (Cursor.lockState == CursorLockMode.Locked)
        {
            Vector2 d = mouse.delta.ReadValue() * mouseSensitivity;
            yaw += d.x;
            pitch = Mathf.Clamp(pitch - d.y, -80f, 80f);
        }
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);

        float x = (kb.dKey.isPressed || kb.rightArrowKey.isPressed ? 1 : 0) - (kb.aKey.isPressed || kb.leftArrowKey.isPressed ? 1 : 0);
        float z = (kb.wKey.isPressed || kb.upArrowKey.isPressed ? 1 : 0) - (kb.sKey.isPressed || kb.downArrowKey.isPressed ? 1 : 0);
        Vector3 move = Vector3.ClampMagnitude(transform.right * x + transform.forward * z, 1f) * walkSpeed;

        verticalVelocity = cc.isGrounded ? -1f : verticalVelocity + Physics.gravity.y * Time.deltaTime;
        cc.Move((move + Vector3.up * verticalVelocity) * Time.deltaTime);
    }

    void LateUpdate()
    {
        if (!active) return;
        playerCamera.transform.SetPositionAndRotation(
            transform.position + Vector3.up * eyeHeight,
            Quaternion.Euler(pitch, yaw, 0f));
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
