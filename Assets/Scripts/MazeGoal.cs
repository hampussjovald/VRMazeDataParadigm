using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Sits on the exit of the maze. StudyLogger calls Reached() when the participant
/// walks onto the goal tile. Hook up a "well done" screen, sound, etc. in onReached.
/// </summary>
public class MazeGoal : MonoBehaviour
{
    public UnityEvent onReached;

    public void Reached()
    {
        onReached?.Invoke();
    }
}
