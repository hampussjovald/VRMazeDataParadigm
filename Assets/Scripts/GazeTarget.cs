using UnityEngine;

/// <summary>Area-of-interest (AOI) categories used in the gaze log.</summary>
public enum AOICategory { Building, Sidewalk, Road, Landmark, StreetProp, Goal, Collectible, Timer, Other }

/// <summary>
/// Labels an object as an area of interest. When the gaze ray hits a collider on this
/// object (or on a child of it), the logger writes this id and category.
/// The maze generator adds it to everything it builds automatically.
/// </summary>
public class GazeTarget : MonoBehaviour
{
    public string targetId = "";
    public AOICategory category = AOICategory.Other;
    [Tooltip("Maze tile this object stands on (-1 if none).")]
    public Vector2Int tile = new Vector2Int(-1, -1);
}
