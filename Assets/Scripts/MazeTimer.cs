using TMPro;
using UnityEngine;
using UnityEngine.Events;

public enum TimerMode { Off, CountUp, Countdown }

/// <summary>
/// Clock for the maze, shown as a small "watch" display.
///
///   Countdown: starts at Start Seconds, each collectible adds Bonus Per Collectible.
///              At 0 the trial ends with reason "time_out". (the TIMED condition)
///   CountUp:   shows elapsed time only, no pressure. Use this in the untimed condition so
///              both conditions have the same display and only the time pressure differs.
///   Off:       no clock (the coin counter can still be shown).
///
/// In VR the display sits on the left controller like a wristwatch; in desktop test mode it
/// sits in the lower-left corner of the view. It is a gaze target (category "Timer"), so the
/// data shows how often and how long participants check the clock.
///
/// Comparison (timed only, inspired by the social-evaluation part of the Montreal Imaging
/// Stress Task): the watch also shows how many coins an "average player" would have by now,
/// and turns red when the participant is behind. The reference player collects its coins at
/// an even pace and finishes after Reference Finish Seconds (or Reference Fraction of the
/// full time budget). It is a scripted reference, not real data: debrief participants afterwards.
///
/// Put this on the same GameObject as StudyLogger. It starts and stops with the logger's trial.
/// </summary>
public class MazeTimer : MonoBehaviour
{
    [Header("References")]
    public StudyLogger logger;
    public MazeCityGenerator maze;

    [Header("Timer")]
    public TimerMode mode = TimerMode.Countdown;
    [Tooltip("Countdown starting time in seconds. Tune it with a pilot run.")]
    public float startSeconds = 90f;
    [Tooltip("Seconds added for each collectible picked up (countdown only).")]
    public float bonusPerCollectible = 30f;
    [Tooltip("Maximum time on the clock (countdown only). 0 = no cap.")]
    public float maxSeconds = 0f;
    [Tooltip("Below this many seconds the clock turns red and ticks.")]
    public float warningSeconds = 15f;

    [Header("Display")]
    public bool showDisplay = true;
    public bool showCollectibleCount = true;
    [Tooltip("Left controller (XR Origin > Camera Offset > Left Controller). Found by name if empty.")]
    public Transform wristAnchor;
    public Vector3 wristLocalPosition = new Vector3(0f, 0.04f, -0.03f);
    public Vector3 wristLocalRotation = new Vector3(50f, 0f, 0f);
    [Tooltip("Where the display sits in desktop test mode, relative to the camera.")]
    public Vector3 cameraLocalPosition = new Vector3(-0.22f, -0.15f, 0.5f);
    public float textSize = 0.25f;
    public Vector2 panelSize = new Vector2(0.14f, 0.08f);

    [Header("Comparison with an 'average player' (timed condition)")]
    public bool showComparison = true;
    [Tooltip("Also show the comparison in the untimed condition (normally off: it adds pressure).")]
    public bool comparisonInUntimed = false;
    [Tooltip("Seconds the reference player needs for everything incl. the exit. 0 = use Reference Fraction.")]
    public float referenceFinishSeconds = 0f;
    [Tooltip("Reference finish time as a share of the full time budget (start + all bonuses).")]
    [Range(0.3f, 1f)] public float referenceFraction = 0.8f;
    public string comparisonLabel = "Avg";

    [Header("Sounds (optional)")]
    public AudioClip bonusSound;
    public AudioClip warningTickSound;
    public AudioClip timeOutSound;

    [Header("Events")]
    public UnityEvent onTimeOut;

    // ---- Values read by StudyLogger ----
    public bool IsCountdown => mode == TimerMode.Countdown;
    public float Remaining { get; private set; }
    public float Elapsed { get; private set; }
    public float MinRemaining { get; private set; }
    public float TotalBonus { get; private set; }
    /// <summary>Untimed time this participant's limit was based on (-1 = fixed limit). Set by ConditionSession.</summary>
    [HideInInspector] public float personalBasisSeconds = -1f;
    public bool ComparisonActive => showComparison && maze != null && maze.CollectibleTotal > 0 &&
                                    (mode == TimerMode.Countdown || comparisonInUntimed);
    /// <summary>Full time budget if every coin is collected.</summary>
    public float FullBudget => startSeconds + bonusPerCollectible * (maze != null ? maze.CollectibleTotal : 0);
    public float ReferenceFinish => referenceFinishSeconds > 0f ? referenceFinishSeconds : FullBudget * referenceFraction;
    /// <summary>Coins the reference player would have at the current time.</summary>
    public int ReferenceCoins
    {
        get
        {
            int n = maze != null ? maze.CollectibleTotal : 0;
            if (n == 0) return 0;
            float perCoin = ReferenceFinish * 0.85f / n; // last 15 % of its time goes to walking to the exit
            return Mathf.Clamp(Mathf.FloorToInt(Elapsed / perCoin), 0, n);
        }
    }

    bool behind;

    bool running;
    bool warned;
    int lastTickSecond = -1;
    float bonusPopupUntil;
    float lastBonus;
    Transform displayRoot;
    TextMeshPro text;
    AudioSource audioSource;

    void Start()
    {
        if (logger == null) logger = GetComponent<StudyLogger>();
        if (logger == null) logger = FindAnyObjectByType<StudyLogger>();
        if (maze == null) maze = GetComponent<MazeCityGenerator>();
        if (maze == null) maze = FindAnyObjectByType<MazeCityGenerator>();
        if (logger == null)
        {
            Debug.LogError($"MazeTimer on '{name}': no StudyLogger found in the scene. Put MazeTimer on the Maze object next to StudyLogger.", this);
            enabled = false;
            return;
        }

        // The logger calls TrialStarted / TrialEnded / CollectibleCollected on this timer directly
        if (logger.timer == null) logger.timer = this;
        if (logger.timer != this)
            Debug.LogWarning("MazeTimer: StudyLogger's Timer field points to a different MazeTimer. Bonuses go to that one.");

        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;

        BuildDisplay();
        ResetClock();
    }

    /// <summary>Puts the clock back to its starting value (called when a maze is loaded).</summary>
    public void ResetClock()
    {
        running = false;
        warned = false;
        lastTickSecond = -1;
        Remaining = startSeconds;
        MinRemaining = startSeconds;
        Elapsed = 0f;
        TotalBonus = 0f;
        bonusPopupUntil = 0f;
        behind = false;
        RefreshDisplay();
    }

    /// <summary>Called by StudyLogger when recording starts.</summary>
    public void TrialStarted()
    {
        PlaceDisplay();
        ResetClock();
        running = mode != TimerMode.Off;
    }

    /// <summary>Called by StudyLogger when the trial ends.</summary>
    public void TrialEnded()
    {
        running = false;
        RefreshDisplay();
    }

    /// <summary>Called by StudyLogger each time a collectible is picked up.</summary>
    public void CollectibleCollected(int collected, int total)
    {
        if (mode != TimerMode.Countdown) return;
        if (!running)
        {
            Debug.LogWarning("MazeTimer: coin collected, but the countdown is not running, so no time was added.");
            return;
        }
        if (bonusPerCollectible <= 0f)
            Debug.LogWarning("MazeTimer: Bonus Per Collectible is 0, so no time was added.");

        float before = Remaining;
        Remaining += bonusPerCollectible;
        if (maxSeconds > 0f) Remaining = Mathf.Min(Remaining, maxSeconds);
        lastBonus = Remaining - before;
        TotalBonus += lastBonus;
        if (Remaining > warningSeconds) warned = false;

        bonusPopupUntil = Time.unscaledTime + 2.5f;
        if (bonusSound != null) audioSource.PlayOneShot(bonusSound);
        logger.LogCustomEvent("time_bonus", $"+{lastBonus:0.0}s remaining {Remaining:0.0}s");
        Debug.Log($"MazeTimer: coin {collected}/{total} -> +{lastBonus:0.0} s, clock now {Remaining:0.0} s");
    }

    void Update()
    {
        if (running)
        {
            float dt = Time.unscaledDeltaTime;
            Elapsed += dt;

            if (mode == TimerMode.Countdown)
            {
                Remaining -= dt;
                MinRemaining = Mathf.Min(MinRemaining, Mathf.Max(0f, Remaining));

                if (!warned && Remaining <= warningSeconds)
                {
                    warned = true;
                    logger.LogCustomEvent("time_warning", $"{Remaining:0.0}s left");
                }

                int sec = Mathf.CeilToInt(Remaining);
                if (Remaining <= warningSeconds && sec != lastTickSecond)
                {
                    lastTickSecond = sec;
                    if (warningTickSound != null) audioSource.PlayOneShot(warningTickSound);
                }

                if (Remaining <= 0f)
                {
                    Remaining = 0f;
                    running = false;
                    if (timeOutSound != null) audioSource.PlayOneShot(timeOutSound);
                    logger.LogCustomEvent("time_out", "");
                    onTimeOut?.Invoke();
                    logger.EndTrial("time_out");
                }
            }
        }

        if (running && ComparisonActive) TrackComparison();
        RefreshDisplay();
    }

    void TrackComparison()
    {
        int you = maze.CollectedCount, reference = ReferenceCoins;
        bool nowBehind = you < reference && !maze.AllCollected;
        if (nowBehind == behind) return;
        behind = nowBehind;
        logger.LogCustomEvent(behind ? "comparison_behind" : "comparison_caught_up", $"you {you} {comparisonLabel.Replace(' ', '_')} {reference}");
    }

    // ------------------------------------------------------------------
    // Display
    // ------------------------------------------------------------------

    void BuildDisplay()
    {
        if (!showDisplay) return;

        if (wristAnchor == null)
        {
            var found = GameObject.Find("Left Controller");
            if (found != null) wristAnchor = found.transform;
        }

        displayRoot = new GameObject("TimerDisplay").transform;
        PlaceDisplay();

        // Dark background panel
        var panel = GameObject.CreatePrimitive(PrimitiveType.Quad);
        panel.name = "Panel";
        panel.transform.SetParent(displayRoot, false);
        panel.transform.localPosition = new Vector3(0f, 0f, 0.002f);
        panel.transform.localScale = new Vector3(panelSize.x, panelSize.y, 1f);
        Destroy(panel.GetComponent<Collider>());
        var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color"));
        mat.color = new Color(0.05f, 0.05f, 0.08f);
        panel.GetComponent<Renderer>().sharedMaterial = mat;

        // Text
        var textGo = new GameObject("Text");
        textGo.transform.SetParent(displayRoot, false);
        text = textGo.AddComponent<TextMeshPro>();
        text.rectTransform.sizeDelta = panelSize;
        text.fontSize = textSize;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.color = Color.white;

        // Gaze target, so glances at the clock show up in the data
        var box = displayRoot.gameObject.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(panelSize.x, panelSize.y, 0.01f);
        var gt = displayRoot.gameObject.AddComponent<GazeTarget>();
        gt.targetId = "Timer";
        gt.category = AOICategory.Timer;
    }

    /// <summary>
    /// Wrist in VR, lower-left of the view in desktop mode. Called again at trial start,
    /// because the headset may finish starting up after this script's Start().
    /// </summary>
    void PlaceDisplay()
    {
        if (displayRoot == null) return;
        bool vr = DesktopTestController.IsHeadsetRunning() && !DesktopTestController.DesktopActive;
        if (vr && wristAnchor != null)
        {
            displayRoot.SetParent(wristAnchor, false);
            displayRoot.localPosition = wristLocalPosition;
            displayRoot.localRotation = Quaternion.Euler(wristLocalRotation);
        }
        else
        {
            var cam = logger.hmdCamera != null ? logger.hmdCamera : Camera.main;
            displayRoot.SetParent(cam.transform, false);
            displayRoot.localPosition = cameraLocalPosition;
            displayRoot.localRotation = Quaternion.identity;
        }
    }

    // What the display shows changes about once a second: the text is only rebuilt then, not every frame
    TimerMode shownMode;
    int shownSeconds = int.MinValue, shownYou = -1, shownTotal = -1, shownReference = -1, shownFlags = -1, shownBonus;
    string shownLabel;

    void RefreshDisplay()
    {
        if (text == null) return;

        float clock = mode == TimerMode.Countdown ? Remaining : (mode == TimerMode.CountUp ? Elapsed : 0f);
        int seconds = Mathf.FloorToInt(Mathf.Max(0f, clock));
        bool coins = showCollectibleCount && maze != null && maze.CollectibleTotal > 0;
        int total = coins ? maze.CollectibleTotal : 0, collectedNow = coins ? maze.CollectedCount : 0;
        bool exitOpen = coins && maze.AllCollected;
        bool comparing = coins && !exitOpen && ComparisonActive;
        int referenceNow = comparing ? ReferenceCoins : 0;
        bool popup = Time.unscaledTime < bonusPopupUntil;
        int flags = (mode == TimerMode.Countdown && Remaining <= warningSeconds ? 1 : 0) | (exitOpen ? 2 : 0)
                  | (comparing ? 4 : 0) | (popup ? 8 : 0);
        int bonusNow = popup ? Mathf.RoundToInt(lastBonus * 100f) : 0;
        if (mode == shownMode && seconds == shownSeconds && collectedNow == shownYou && total == shownTotal &&
            referenceNow == shownReference && flags == shownFlags && bonusNow == shownBonus && (object)comparisonLabel == (object)shownLabel)
            return;
        shownMode = mode;
        shownSeconds = seconds;
        shownYou = collectedNow;
        shownTotal = total;
        shownReference = referenceNow;
        shownFlags = flags;
        shownBonus = bonusNow;
        shownLabel = comparisonLabel;

        string line1 = "";
        Color c = Color.white;
        if (mode == TimerMode.Countdown)
        {
            line1 = FormatTime(Remaining);
            if (Remaining <= warningSeconds) c = new Color(1f, 0.25f, 0.2f);
        }
        else if (mode == TimerMode.CountUp)
        {
            line1 = FormatTime(Elapsed);
        }

        string line2 = "";
        if (showCollectibleCount && maze != null && maze.CollectibleTotal > 0)
        {
            int n = maze.CollectibleTotal, you = maze.CollectedCount;
            if (maze.AllCollected)
                line2 = "<color=#5f5>EXIT OPEN</color>";
            else if (ComparisonActive)
            {
                int reference = ReferenceCoins;
                string yourCol = you < reference ? "#ff5544" : "#ffffff";
                line2 = $"<size=60%><color={yourCol}>You {you}/{n}</color>  <color=#aaaaaa>{comparisonLabel} {reference}/{n}</color></size>";
            }
            else
                line2 = $"<size=70%>Coins {you}/{n}</size>";
        }

        if (Time.unscaledTime < bonusPopupUntil)
            line2 = $"<color=#5f5><b>+{lastBonus:0} s</b></color>";

        text.color = c;
        text.text = string.IsNullOrEmpty(line1) ? line2 : (string.IsNullOrEmpty(line2) ? line1 : line1 + "\n" + line2);
    }

    static string FormatTime(float s)
    {
        s = Mathf.Max(0f, s);
        int m = Mathf.FloorToInt(s / 60f);
        int sec = Mathf.FloorToInt(s % 60f);
        return $"{m}:{sec:00}";
    }
}
