using UnityEngine;

/// <summary>
/// Keeps the player rig inside the city. The walls and the invisible boundary already do that when walking, but
/// no-clip flies through them, so this puts the rig back inside the outline of the city if it ever gets outside,
/// and back at the start tile if it falls below the ground. It is added to the XR Origin by MazeCityGenerator.
/// </summary>
[DefaultExecutionOrder(100)] // after the movement scripts
public class CityContainment : MonoBehaviour
{
    public MazeCityGenerator maze;

    const float Inset = 0.5f;     // stay this far inside the outline
    const float FloorLimit = -3f; // below this the player has fallen out of the map
    const float CeilingLimit = 150f;

    CharacterController cc;

    void LateUpdate()
    {
        if (maze == null) return;

        Bounds b = maze.CityBounds;
        if (b.size.x <= 2f * Inset || b.size.z <= 2f * Inset) return;
        Vector3 p = transform.position;
        Vector3 q = p;

        if (p.y < FloorLimit)
        {
            q = maze.transform.TransformPoint(maze.TilePos(maze.StartTile.x, maze.StartTile.y));
            q.y = 0.02f;
        }
        else
        {
            q.x = Mathf.Clamp(q.x, b.min.x + Inset, b.max.x - Inset);
            q.z = Mathf.Clamp(q.z, b.min.z + Inset, b.max.z - Inset);
            q.y = Mathf.Min(q.y, CeilingLimit);
        }

        if ((q - p).sqrMagnitude < 1e-8f) return;

        if (cc == null) cc = GetComponent<CharacterController>();
        bool wasEnabled = cc != null && cc.enabled;
        if (wasEnabled) cc.enabled = false; // otherwise the controller overrides the move
        transform.position = q;
        if (wasEnabled) cc.enabled = true;
    }
}
