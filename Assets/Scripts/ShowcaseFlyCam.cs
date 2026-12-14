using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Free-fly camera for the material showcase scene.
/// WASD = move, Q/E = down/up, Shift = fast, mouse = look,
/// Esc = free the cursor, click = capture it again.
/// Also turns the cube labels so they always face you.
/// </summary>
public class ShowcaseFlyCam : MonoBehaviour
{
    public float moveSpeed = 6f;
    public float fastMultiplier = 4f;
    public float mouseSensitivity = 0.1f;
    public Transform[] labels;

    float yaw, pitch;

    void Start()
    {
        Vector3 e = transform.eulerAngles;
        yaw = e.y;
        pitch = e.x > 180f ? e.x - 360f : e.x;
        Lock(true);
    }

    void Update()
    {
        var kb = Keyboard.current;
        var mouse = Mouse.current;
        if (kb == null || mouse == null) return;

        if (kb.escapeKey.wasPressedThisFrame) Lock(false);
        if (mouse.leftButton.wasPressedThisFrame) Lock(true);

        if (Cursor.lockState == CursorLockMode.Locked)
        {
            Vector2 d = mouse.delta.ReadValue() * mouseSensitivity;
            yaw += d.x;
            pitch = Mathf.Clamp(pitch - d.y, -89f, 89f);
        }
        transform.rotation = Quaternion.Euler(pitch, yaw, 0f);

        float x = (kb.dKey.isPressed ? 1 : 0) - (kb.aKey.isPressed ? 1 : 0);
        float z = (kb.wKey.isPressed ? 1 : 0) - (kb.sKey.isPressed ? 1 : 0);
        float y = (kb.eKey.isPressed ? 1 : 0) - (kb.qKey.isPressed ? 1 : 0);
        float speed = moveSpeed * (kb.leftShiftKey.isPressed ? fastMultiplier : 1f);
        Vector3 move = transform.right * x + transform.forward * z + Vector3.up * y;
        transform.position += Vector3.ClampMagnitude(move, 1f) * speed * Time.deltaTime;
    }

    void LateUpdate()
    {
        if (labels == null) return;
        Quaternion face = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        foreach (var l in labels)
            if (l != null) l.rotation = face;
    }

    static void Lock(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }
}
