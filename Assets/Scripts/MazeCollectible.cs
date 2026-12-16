using UnityEngine;

/// <summary>
/// One collectible in the maze. Created by MazeCityGenerator; StudyLogger detects when the
/// participant walks up to it and calls MazeCityGenerator.Collect().
/// </summary>
public class MazeCollectible : MonoBehaviour
{
    public string id;
    public int index;
    public Vector2Int tile;
    public bool collected;

    [Tooltip("Spin and bob. Movement attracts the eye, so keep this the same for every participant.")]
    public bool animate = true;
    public float spinDegreesPerSecond = 60f;
    public float bobHeight = 0.08f;

    Vector3 basePosition;

    void Start()
    {
        basePosition = transform.localPosition;
    }

    void Update()
    {
        if (!animate) return;
        transform.Rotate(0f, spinDegreesPerSecond * Time.deltaTime, 0f, Space.World);
        transform.localPosition = basePosition + Vector3.up * (Mathf.Sin(Time.time * 2f) * bobHeight);
    }
}
