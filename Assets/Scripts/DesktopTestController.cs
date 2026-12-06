using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

/// <summary>
/// Lets you walk the maze with keyboard + mouse when no VR headset is connected.
/// Put it on the XR Origin (XR Rig). If a headset IS running, it switches itself off,
/// so you can leave it in the scene permanently.
///
/// Controls: WASD / arrow keys = walk, mouse = look, Esc = free the cursor, click = capture it again.
/// Gaze is logged as head direction (the centre of the screen), marked "head" in the data.
/// </summary>
[DefaultExecutionOrder(-50)] // move before StudyLogger records the frame
[RequireComponent(typeof(CharacterController))]
public class DesktopTestController : MonoBehaviour
{
    public Camera playerCamera;
    [Tooltip("Use desktop controls even if a headset is detected.")]
    public bool forceDesktop = false;
    public float eyeHeight = 1.7f;
    [Tooltip("Keep this the same as the VR move speed so test data looks like real data.")]
    public float walkSpeed = 1.5f;
    public float mouseSensitivity = 0.1f;

    CharacterController cc;
    float yaw, pitch, verticalVelocity;

    void Start()
    {
        if (!forceDesktop && XRSettings.isDeviceActive)
        {
            enabled = false; // real headset in use
            return;
        }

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
        Debug.Log("DesktopTestController: no headset found, using keyboard + mouse.");
    }

    void Update()
    {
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
        playerCamera.transform.SetPositionAndRotation(
            transform.position + Vector3.up * eyeHeight,
            Quaternion.Euler(pitch, yaw, 0f));
    }

    static void LockCursor(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }
}
