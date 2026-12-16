using System.Collections;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Runs the two conditions for one participant in a single Play session:
///   untimed (no time pressure, clock counts up) and timed (countdown, coins add time).
///
/// Each participant plays two DIFFERENT mazes (A and B, chosen with similar difficulty using
/// "Find Matched Seeds"), so the second run isn't easier just because they know the layout.
/// Order = FixedSameForAll (default): everyone plays untimed on maze A, then timed on maze B.
///   Simplest to read. Choose A and B with "Find Matched Seeds" so they are equally hard,
///   because any difference between the mazes now looks like a timer effect.
///
/// Order = UntimedFirst: everyone plays untimed first, timed second.
/// The mazes still swap between participants, so maze difficulty can't explain a difference:
///
///   odd  participants (P01, P03 ...)   untimed on A  ->  timed on B
///   even participants (P02, P04 ...)   untimed on B  ->  timed on A
///
/// Order = Counterbalanced: which condition comes first also rotates, in groups of 4:
///
///   P01, P05, P09 ...   untimed on A  ->  timed on B
///   P02, P06, P10 ...   timed on A    ->  untimed on B
///   P03, P07, P11 ...   untimed on B  ->  timed on A
///   P04, P08, P12 ...   timed on B    ->  untimed on A
///
/// Personal time limit (like the Montreal Imaging Stress Task, which sets each person's limit
/// just below their own pace): the timed run's clock is based on how long THIS participant
/// needed in their untimed run, scaled to the timed maze's route length and multiplied by
/// Personal Time Factor (0.9 = 10 % less time than their own pace). The untimed time is read
/// from summary.csv, so it also works if run 2 is started in a separate Play session.
///
/// Flow: Play -> run 1 loads -> Enter starts recording -> goal or time-out ->
///       run 2 loads -> Enter -> goal or time-out -> done.
///
/// Put this on the Maze object together with MazeCityGenerator, StudyLogger and MazeTimer.
/// </summary>
[DefaultExecutionOrder(-200)] // runs before the generator, so the generator doesn't build its own maze first
public class ConditionSession : MonoBehaviour
{
    public enum OrderMode { FixedSameForAll, UntimedFirst, Counterbalanced }

    [Header("References")]
    public MazeCityGenerator maze;
    public StudyLogger logger;
    public MazeTimer timer;

    [Header("Participant")]
    [Tooltip("Pick the next free number automatically when Play starts (looks at the data folder). " +
             "Turned off automatically when Only Run is used, so a repeated run keeps the same participant.")]
    public bool autoParticipantNumber = true;
    [Tooltip("1, 2, 3 ... Decides the order. The ID in the files becomes P01, P02 ... " +
             "With Auto Participant Number on, this is filled in for you.")]
    [Min(1)] public int participantNumber = 1;

    [Header("Mazes")]
    [Tooltip("Seed for maze A.")]
    public int seedA = 2026;
    [Tooltip("Seed for maze B. Pick one with 'Find Matched Seeds' on the MazeCityGenerator.")]
    public int seedB = 0;

    [Header("Personal time limit (timed run)")]
    [Tooltip("Base the timed run's time limit on the participant's own untimed run. Needs untimed first.")]
    public bool personalTimeLimit = true;
    [Tooltip("Time budget = factor x own untimed time (scaled to route length). 0.9 = 10 % less than their own pace.")]
    [Range(0.5f, 1.5f)] public float personalTimeFactor = 0.9f;
    [Tooltip("Share of the budget handed out as coin bonuses; the rest is the starting time.")]
    [Range(0f, 0.8f)] public float bonusShare = 0.4f;
    [Tooltip("The clock never starts below this, whatever the participant's pace.")]
    public float minStartSeconds = 30f;
    [Tooltip("Every coin adds at least this much, so pick-ups always feel rewarding (also for fast players).")]
    public float minBonusSeconds = 10f;

    [Header("Conditions")]
    [Tooltip("FixedSameForAll: everyone untimed on A, then timed on B. UntimedFirst: untimed then timed, mazes swap between participants. Counterbalanced: the order also rotates.")]
    public OrderMode order = OrderMode.FixedSameForAll;
    [Tooltip("Clock shown in the untimed condition. CountUp keeps the display the same as in the timed condition.")]
    public TimerMode untimedClock = TimerMode.CountUp;
    [Tooltip("Seconds between the end of run 1 and run 2 appearing.")]
    public float delayBeforeSecondRun = 2f;
    [Tooltip("Run only this run (1 or 2) instead of both, e.g. to repeat a run after a problem. 0 = both.")]
    [Range(0, 2)] public int onlyRun = 0;

    struct Run { public string condition; public string mazeLabel; public int seed; }

    Run[] runs;
    int current = -1;
    bool quitting;
    float defaultStart, defaultBonus;

    void Awake()
    {
        if (maze == null) maze = GetComponent<MazeCityGenerator>();
        if (logger == null) logger = GetComponent<StudyLogger>();
        if (timer == null) timer = GetComponent<MazeTimer>();
        if (maze == null) maze = FindAnyObjectByType<MazeCityGenerator>();
        if (logger == null) logger = FindAnyObjectByType<StudyLogger>();
        if (timer == null) timer = FindAnyObjectByType<MazeTimer>();
        if (maze == null || logger == null || timer == null)
        {
            Debug.LogError("ConditionSession: missing " +
                (maze == null ? "MazeCityGenerator " : "") + (logger == null ? "StudyLogger " : "") + (timer == null ? "MazeTimer " : "") +
                "- put them all on the Maze object.", this);
            enabled = false;
            return;
        }
        maze.generateOnAwake = false;
        Application.quitting += OnQuitting;
    }

    void OnDestroy() => Application.quitting -= OnQuitting;
    void OnQuitting() => quitting = true;

    void Start()
    {
        logger.startOnPlay = false;
        if (autoParticipantNumber && onlyRun == 0) participantNumber = NextFreeParticipantNumber();
        logger.participantId = $"P{participantNumber:00}";
        Debug.Log($"<b>=== PARTICIPANT P{participantNumber:00} ===</b>  (files go to {Path.Combine(logger.OutputFolder, logger.participantId)})");
        logger.onTrialEnded.AddListener(OnTrialEnded);
        defaultStart = timer.startSeconds;
        defaultBonus = timer.bonusPerCollectible;

        var untimedA = new Run { condition = "untimed", mazeLabel = "A", seed = seedA };
        var untimedB = new Run { condition = "untimed", mazeLabel = "B", seed = seedB };
        var timedA = new Run { condition = "timed", mazeLabel = "A", seed = seedA };
        var timedB = new Run { condition = "timed", mazeLabel = "B", seed = seedB };

        if (order == OrderMode.FixedSameForAll)
        {
            runs = new[] { untimedA, timedB };
        }
        else if (order == OrderMode.UntimedFirst)
        {
            runs = participantNumber % 2 == 1
                ? new[] { untimedA, timedB }
                : new[] { untimedB, timedA };
        }
        else
        {
            switch ((participantNumber - 1) % 4)
            {
                case 0: runs = new[] { untimedA, timedB }; break;
                case 1: runs = new[] { timedA, untimedB }; break;
                case 2: runs = new[] { untimedB, timedA }; break;
                default: runs = new[] { timedB, untimedA }; break;
            }
        }

        Debug.Log($"Session P{participantNumber:00}: run 1 = {runs[0].condition} on maze {runs[0].mazeLabel}, " +
                  $"run 2 = {runs[1].condition} on maze {runs[1].mazeLabel}");

        current = onlyRun > 0 ? onlyRun - 2 : -1; // LoadNext() adds 1
        LoadNext();
    }

    void LoadNext()
    {
        current++;
        if (current >= runs.Length || (onlyRun > 0 && current != onlyRun - 1))
        {
            Debug.Log("ConditionSession: all runs done. You can stop Play mode.");
            return;
        }

        Run r = runs[current];
        maze.Generate(r.seed);

        timer.mode = r.condition == "timed" ? TimerMode.Countdown : untimedClock;
        timer.startSeconds = defaultStart;
        timer.bonusPerCollectible = defaultBonus;
        timer.personalBasisSeconds = -1f;
        if (r.condition == "timed" && personalTimeLimit) ApplyPersonalTimeLimit();
        timer.ResetClock();

        logger.condition = r.condition;
        logger.mazeLabel = r.mazeLabel;
        logger.trialNumber = current + 1;

        Debug.Log($"Run {current + 1} of 2 loaded: {r.condition.ToUpper()} on maze {r.mazeLabel} (seed {r.seed}). Press Enter to start.");
    }

    /// <summary>Highest participant number found in the data folder + 1.</summary>
    int NextFreeParticipantNumber()
    {
        int highest = 0;
        string folder = logger.OutputFolder;
        if (Directory.Exists(folder))
        {
            var rx = new Regex(@"^P(\d+)");
            foreach (string path in Directory.GetFileSystemEntries(folder))
            {
                Match m = rx.Match(Path.GetFileName(path));
                if (m.Success && int.TryParse(m.Groups[1].Value, out int n)) highest = Mathf.Max(highest, n);
            }
        }
        return highest + 1;
    }

    /// <summary>Sets the countdown from this participant's own untimed run (read from summary.csv).</summary>
    void ApplyPersonalTimeLimit()
    {
        if (!TryGetUntimedResult(logger.participantId, out float untimedSeconds, out float untimedRouteM))
        {
            Debug.LogWarning($"No completed untimed run found for {logger.participantId} in summary.csv. " +
                             $"Using the fixed timer ({defaultStart:0} s + {defaultBonus:0} s per coin).");
            return;
        }

        float timedRouteM = maze.OptimalRouteMetres;
        float budget = personalTimeFactor * untimedSeconds * (untimedRouteM > 0 ? timedRouteM / untimedRouteM : 1f);
        int n = maze.CollectibleTotal;
        float bonus = n > 0 ? Mathf.Max(minBonusSeconds, budget * bonusShare / n) : 0f;
        float start = Mathf.Max(minStartSeconds, budget - bonus * n);

        timer.startSeconds = Mathf.Round(start);
        timer.bonusPerCollectible = Mathf.Round(bonus);
        timer.personalBasisSeconds = untimedSeconds;

        Debug.Log($"Personal time limit for {logger.participantId}: untimed run took {untimedSeconds:0} s " +
                  $"(route {untimedRouteM:0} m), timed route {timedRouteM:0} m -> start {timer.startSeconds:0} s " +
                  $"+ {timer.bonusPerCollectible:0} s per coin (budget {timer.FullBudget:0} s).");
    }

    /// <summary>Finds the participant's latest untimed run that reached the exit.</summary>
    bool TryGetUntimedResult(string pid, out float seconds, out float routeMetres)
    {
        seconds = routeMetres = 0f;
        string path = Path.Combine(logger.OutputFolder, "summary.csv");
        if (!File.Exists(path)) return false;

        string[] lines = File.ReadAllLines(path);
        if (lines.Length < 2) return false;
        string[] header = lines[0].Split(',');
        int iP = System.Array.IndexOf(header, "participant");
        int iC = System.Array.IndexOf(header, "condition");
        int iR = System.Array.IndexOf(header, "end_reason");
        int iD = System.Array.IndexOf(header, "duration_s");
        int iO = System.Array.IndexOf(header, "optimal_route_m");
        if (iP < 0 || iC < 0 || iR < 0 || iD < 0 || iO < 0) return false;

        bool found = false;
        for (int i = 1; i < lines.Length; i++) // later rows overwrite earlier ones -> latest run wins
        {
            string[] f = lines[i].Split(',');
            if (f.Length != header.Length) continue;
            if (f[iP] != pid || f[iC] != "untimed" || f[iR] != "goal_reached") continue;
            if (float.TryParse(f[iD], NumberStyles.Float, CultureInfo.InvariantCulture, out float d) &&
                float.TryParse(f[iO], NumberStyles.Float, CultureInfo.InvariantCulture, out float o))
            {
                seconds = d; routeMetres = o; found = true;
            }
        }
        return found;
    }

    void OnTrialEnded()
    {
        if (quitting || !isActiveAndEnabled) return;
        StartCoroutine(NextAfterDelay());
    }

    IEnumerator NextAfterDelay()
    {
        yield return new WaitForSeconds(delayBeforeSecondRun);
        LoadNext();
    }
}