using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Sits on the exit of the maze. While collectibles remain, the goal is locked (shown with
/// the locked material) and walking onto it does not end the trial.
/// StudyLogger calls Reached() when the participant arrives with everything collected.
/// </summary>
public class MazeGoal : MonoBehaviour
{
    public Material unlockedMaterial;
    public Material lockedMaterial;
    public UnityEvent onUnlocked;
    public UnityEvent onReached;

    public bool IsLocked { get; private set; }

    public void SetLocked(bool locked)
    {
        bool wasLocked = IsLocked;
        IsLocked = locked;
        var r = GetComponent<Renderer>();
        if (r != null)
        {
            var m = locked ? lockedMaterial : unlockedMaterial;
            if (m != null) r.sharedMaterial = m;
        }
        if (wasLocked && !locked) onUnlocked?.Invoke();
    }

    public void Reached()
    {
        onReached?.Invoke();
    }
}
