using System;
using System.Collections.Generic;
using UnityEngine;

public enum SessionMode { Campaign, Tutorial, Precision, Movement, Reaction }

public enum TargetMotion
{
    Static,
    Horizontal,
    Vertical,
    Circle,
    Blink,
    Relocate,
    RandomOrder,
    RelocateAfterAttempt,
    DoubleAxis,
    Cross
}

[Serializable]
public struct LevelData
{
    public string label;
    [Min(1)] public int targetCount;
    public TargetMotion moveMode;
    [Min(0.01f)] public float scale;
    [Tooltip("Metres per second horizontally. Radians per second for vertical and circular motion.")]
    [Min(0f)] public float speed;
    [Tooltip("Speed of the second target. Zero uses the first speed.")]
    [Min(0f)] public float secondTargetSpeed;
    [Tooltip("Vertical speed in radians per second for Double Axis.")]
    [Min(0f)] public float verticalRate;
    public float phaseOffset;
    [Tooltip("Position within the available space, from -1 to 1 on each axis.")]
    public Vector2 position;
    [Tooltip("Vertical amplitude or circle radius in metres, for the first and second targets.")]
    public Vector2 amplitudes;
    public bool alternateActiveTarget;
    [Min(0.01f)] public float VisibleDuration;
    [Min(0.01f)] public float HiddenDuration;
    [Tooltip("Final visibility in seconds. Zero keeps all exposures at Visible Duration.")]
    [Min(0f)] public float finalVisibleDuration;
    [Tooltip("Movement while a timed target is visible.")]
    public TargetMotion visibleMotion;

    public bool IsTimed => moveMode is TargetMotion.Blink or TargetMotion.Relocate or TargetMotion.RandomOrder;
}

[Serializable]
public struct RunStats
{
    public int Points;
    public int BasePoints;
    public int Hits;
    public int Misses;
    public int Timeouts;
    public int Centers;
    public int BestStreak;

    public int Attempts => Hits + Misses + Timeouts;
    public float HitRate => Attempts > 0 ? (float)Hits / Attempts : 0f;
    public float Accuracy => Attempts > 0 ? BasePoints / (Attempts * 100f) : 0f;

    public void Include(RunStats level)
    {
        Points += level.Points;
        BasePoints += level.BasePoints;
        Hits += level.Hits;
        Misses += level.Misses;
        Timeouts += level.Timeouts;
        Centers += level.Centers;
        BestStreak = Mathf.Max(BestStreak, level.BestStreak);
    }
}

public class SessionManager : MonoBehaviour
{
    private const int AttemptsPerLevel = 10;
    public const int CampaignLevelCount = 10;
    public const int MaxLevelScore = 1700;
    public const int MaxCampaignScore = CampaignLevelCount * MaxLevelScore;

    public static SessionManager Instance { get; private set; }

    [SerializeField] private LevelData[] levels;

    public event Action<int, int, int> OnSessionUpdated;
    public event Action OnLevelCompleted;
    public event Action<int, bool> OnShotResolved;
    public event Action<RunStats, ProgressionManager.RewardBreakdown, int?> OnSessionFinished;
    public event Action OnSessionStopped;

    private readonly List<Target> _targets = new();
    private Transform _wallRoot;
    private Vector2 _wallBounds;
    private int _currentLevel;
    private int _attemptsLeft;
    private RunStats _acceptedStats;
    private ProgressionManager.RewardBreakdown _campaignRewards;
    private RunStats _levelStats;
    private readonly int[] _baseScores = new int[AttemptsPerLevel];
    private int _shotBasePoints;
    private int _hitStreak;
    private int _precisionStreak;
    private bool _running;
    private bool _shotInProgress;
    private bool _trackingSuspended;
    private double _pausedAt;
    private double _pausedDuration;
    private Target _activeTarget;
    private double _phaseEndsAt;
    private float _exposureDuration;
    private int _visibleTargetIndex = -1;
    private int _lastTargetIndex = -1;
    [Header("Hit feedback")]
    [SerializeField] private FloatingScore floatingScorePrefab;
    [SerializeField] private Transform hitFeedbackRoot;
    [SerializeField] private Vector3 scoreOffset = new(.11f, .075f, .047f);

#if UNITY_EDITOR
    public bool IsEditorSimulation { get; private set; }

    public void StartEditorSimulation(Transform wallRoot, Vector2 wallBounds, SessionMode mode = SessionMode.Campaign, bool tutorialUsesHands = false) =>
        StartSessionCore(wallRoot, wallBounds, true, mode, tutorialUsesHands);
#endif

    public SessionMode Mode { get; private set; }
    public bool IsTraining => Mode != SessionMode.Campaign;
    public bool IsTutorial => Mode == SessionMode.Tutorial;
    public int TutorialStep { get; private set; }
    public bool TutorialUsesHands { get; private set; }
    public bool IsRunning => _running;

    private LevelData ActiveLevel => Mode switch
    {
        SessionMode.Tutorial => TutorialStep == 3 ? levels[7] : levels[0],
        SessionMode.Precision => levels[0],
        SessionMode.Movement => levels[2],
        SessionMode.Reaction => levels[7],
        _ => levels[_currentLevel]
    };
    public bool IsPaused { get; private set; }
    public bool AwaitingLevelAcceptance { get; private set; }
    public int CurrentLevelNumber => _currentLevel + 1;
    public string GetLevelName(int index) => levels[index].label;
    public bool IsFinalLevel => _currentLevel == levels.Length - 1;
    public RunStats CurrentLevelStats => _levelStats;
    public int AttemptsLeft => _attemptsLeft;
    public int CurrentCampaignScore => _acceptedStats.Points + _levelStats.Points;
    public bool IsWallTrackingLost => _trackingSuspended;
    private bool IsClockPaused => IsPaused || _trackingSuspended;
    public double GameTime => (IsClockPaused ? _pausedAt : Time.timeAsDouble) - _pausedDuration;

    public bool SetPaused(bool paused)
    {
        if (!_running || _wallRoot == null || _shotInProgress) return false;
        if (AwaitingLevelAcceptance || paused == IsPaused) return true;

        bool wasPaused = IsClockPaused;
        IsPaused = paused;
        UpdatePauseClock(wasPaused);
        return true;
    }

    public void SetWallTracking(bool tracking)
    {
        if (!_running || _trackingSuspended == !tracking) return;
        bool wasPaused = IsClockPaused;
        _trackingSuspended = !tracking;
        UpdatePauseClock(wasPaused);
        if (!tracking) ClearHitFeedback();
        OnSessionUpdated?.Invoke(CurrentLevelNumber, _attemptsLeft, CurrentCampaignScore);
    }

    private void UpdatePauseClock(bool wasPaused)
    {
        if (wasPaused == IsClockPaused) return;
        if (IsClockPaused)
            _pausedAt = Time.timeAsDouble;
        else
            _pausedDuration += Time.timeAsDouble - _pausedAt;
    }

    public string Status => !_running ? "Idle" : _trackingSuspended ? "Waiting for wall tracking" : IsPaused ? "Paused" :
        AwaitingLevelAcceptance ? "Level results" : IsTraining ? CurrentLevelName : $"Level {_currentLevel + 1} / {_attemptsLeft} left";
    public bool IsAlternating => _activeTarget != null;
    public string CurrentLevelName => !_running ? "" : IsTraining ? Mode.ToString() : ActiveLevel.label;
    public int ComboStreak => _precisionStreak;
    private int ComboFactorTwice => _precisionStreak >= 5 ? 4 : _precisionStreak >= 3 ? 3 : 2;
    public float ComboMultiplier => ComboFactorTwice * .5f;

    private void Awake() => Instance = this;

    private void OnDisable() => StopSession();

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        if (!_running) return;
        if (_wallRoot == null)
        {
            StopSession();
            return;
        }

        if (IsClockPaused || AwaitingLevelAcceptance) return;

        double now = GameTime;

        LevelData data = ActiveLevel;
        if (!data.IsTimed) return;
        if ((IsTraining || _attemptsLeft > 0) && !_shotInProgress && now >= _phaseEndsAt)
        {
            if (_visibleTargetIndex >= 0)
            {
                if (!IsTraining) _attemptsLeft--;
                _shotBasePoints = 0;
                CompleteAttempt(now, timedOut: true);
            }
            else
                ShowTimedTarget(data, now);
        }

        PublishTimer(now);
    }

    public void StartSession(Transform wallRoot, Vector2 wallBounds, SessionMode mode = SessionMode.Campaign, bool tutorialUsesHands = false) =>
        StartSessionCore(wallRoot, wallBounds, false, mode, tutorialUsesHands);

    private void StartSessionCore(Transform wallRoot, Vector2 wallBounds, bool editorSimulation, SessionMode mode, bool tutorialUsesHands)
    {
        StopSession();
        if (wallRoot == null || wallBounds.x <= 0f || wallBounds.y <= 0f ||
            levels == null || levels.Length == 0 || (mode != SessionMode.Campaign && levels.Length < 8) || TargetPool.Instance == null)
        {
            Debug.LogWarning("[Target] Session could not start: check the wall, pool and levels.", this);
            return;
        }

#if UNITY_EDITOR
        IsEditorSimulation = editorSimulation;
#endif
        Mode = mode;
        TutorialUsesHands = tutorialUsesHands;
        _wallRoot = wallRoot;
        _wallBounds = wallBounds;
        _running = true;
        if (!IsTraining) ProgressionManager.Instance?.ResetStreak();
        Debug.Log("[Target] Session started.", this);
        LoadLevel();
    }

    public void StopSession()
    {
        bool wasRunning = _running;
        bool wasCampaign = !IsTraining;
        Mode = SessionMode.Campaign;
        TutorialStep = 0;
        TutorialUsesHands = false;
        _running = false;
        IsPaused = false;
        _trackingSuspended = false;
        _pausedAt = 0d;
        _pausedDuration = 0d;
#if UNITY_EDITOR
        IsEditorSimulation = false;
#endif
        _shotInProgress = false;
        _shotBasePoints = 0;
        _hitStreak = 0;
        _precisionStreak = 0;
        _attemptsLeft = 0;
        _currentLevel = 0;
        _acceptedStats = default;
        _campaignRewards = default;
        _levelStats = default;
        AwaitingLevelAcceptance = false;
        _wallRoot = null;
        ClearLevel();
        ClearHitFeedback();
        if (wasRunning)
        {
            if (wasCampaign) ProgressionManager.Instance?.ResetStreak();
            Debug.Log("[Target] Session stopped.", this);
            OnSessionStopped?.Invoke();
        }
    }

    public bool CanShoot() => _running && !IsClockPaused && _wallRoot != null && (IsTraining || _attemptsLeft > 0) && !_shotInProgress &&
        (!ActiveLevel.IsTimed || (_visibleTargetIndex >= 0 && GameTime < _phaseEndsAt));

    public bool BeginShot()
    {
        if (!CanShoot()) return false;
        _shotInProgress = true;
        _shotBasePoints = 0;
        if (!IsTraining) _attemptsLeft--;
        return true;
    }

    public bool RegisterHit(Target target, int basePoints)
    {
        if (!_shotInProgress || _shotBasePoints != 0 || basePoints <= 0 || !_targets.Contains(target) ||
            (_activeTarget != null && _activeTarget != target))
            return false;

        _shotBasePoints = basePoints;
        _hitStreak++;
        _precisionStreak = basePoints >= 75 ? _precisionStreak + 1 : 0;
        _levelStats.BasePoints += basePoints;
        // Use integer arithmetic so positive half points always round upward.
        int awardedPoints = (basePoints * ComboFactorTwice + 1) / 2;
        _levelStats.Points += awardedPoints;
        if (floatingScorePrefab != null && hitFeedbackRoot != null)
        {
            Vector3 position = target.transform.position
                + target.transform.right * scoreOffset.x
                + target.transform.forward * scoreOffset.y
                + target.transform.up * scoreOffset.z;
            Instantiate(floatingScorePrefab, position, Quaternion.identity, hitFeedbackRoot).Show(awardedPoints, ComboMultiplier, this);
        }
        return true;
    }

    public void EndShot()
    {
        if (!_shotInProgress) return;
        _shotInProgress = false;
        CompleteAttempt(GameTime);
    }

    private void CompleteAttempt(double now, bool timedOut = false)
    {
        LevelData data = ActiveLevel;
        if (data.IsTimed)
        {
            // BeginShot rejects an elapsed deadline. Update and EndShot both close this exposure here.
            _targets[_visibleTargetIndex].SetVisible(false);
            _visibleTargetIndex = -1;
            _phaseEndsAt = now + (data.HiddenDuration > 0f ? data.HiddenDuration : 1f);
        }

        if (_activeTarget != null)
            SetActiveTarget(_activeTarget == _targets[0] ? _targets[1] : _targets[0]);

        if (data.moveMode == TargetMotion.RelocateAfterAttempt)
            _targets[0].Relocate(true);

        if (!IsTraining) _baseScores[AttemptsPerLevel - _attemptsLeft - 1] = _shotBasePoints;
        if (_shotBasePoints > 0)
        {
            _levelStats.Hits++;
            if (_shotBasePoints == 100) _levelStats.Centers++;
            _levelStats.BestStreak = Mathf.Max(_levelStats.BestStreak, _hitStreak);
        }
        else
        {
            _hitStreak = 0;
            _precisionStreak = 0;
            if (timedOut) _levelStats.Timeouts++;
            else _levelStats.Misses++;
        }

        if (!IsTraining && _attemptsLeft == 0)
        {
            AwaitingLevelAcceptance = true;
            ClearLevel();
        }

        OnSessionUpdated?.Invoke(CurrentLevelNumber, _attemptsLeft, CurrentCampaignScore);
        if (!timedOut) OnShotResolved?.Invoke(_shotBasePoints, _shotBasePoints >= 75 && (_precisionStreak is 3 or 5));
        if (AwaitingLevelAcceptance) OnLevelCompleted?.Invoke();
        if (IsTutorial && ((TutorialStep == 1 && _shotBasePoints > 0) ||
            (TutorialStep == 2 && _precisionStreak >= 3) || (TutorialStep == 3 && _shotBasePoints > 0)))
            AdvanceTutorial();
    }

    public void SetTutorialInput(bool useHands)
    {
        if (!IsTutorial || TutorialUsesHands == useHands) return;
        TutorialUsesHands = useHands;
        OnSessionUpdated?.Invoke(CurrentLevelNumber, _attemptsLeft, CurrentCampaignScore);
    }

    public void AdvanceTutorial()
    {
        if (!IsTutorial || IsClockPaused || TutorialStep >= 5) return;
        bool wasTimed = ActiveLevel.IsTimed;
        TutorialStep++;
        if (wasTimed != ActiveLevel.IsTimed)
            LoadLevel(keepStats: true);
        else
            OnSessionUpdated?.Invoke(CurrentLevelNumber, _attemptsLeft, CurrentCampaignScore);
    }

    public Vector2 GetRequiredWallSize()
    {
        var pool = TargetPool.Instance;
        if (pool == null || levels == null) return Vector2.zero;

        Vector2 required = Vector2.zero;
        foreach (var level in levels)
        {
            int count = Mathf.Max(1, level.targetCount);
            bool highlight = level.alternateActiveTarget && count == 2 && !level.IsTimed;
            Vector2 footprint = pool.GetTargetFootprint(level.scale, highlight);
            required = Vector2.Max(required, new Vector2(footprint.x * count, footprint.y));
        }
        return required;
    }

    private void LoadLevel(bool keepStats = false)
    {
        ClearLevel();
        LevelData data = ActiveLevel;
        _attemptsLeft = IsTraining ? 0 : AttemptsPerLevel;
        if (!keepStats) _levelStats = default;
        _hitStreak = 0;
        _precisionStreak = 0;
        _shotBasePoints = 0;
        Array.Clear(_baseScores, 0, _baseScores.Length);

        int count = Mathf.Max(1, data.targetCount);
        bool alternate = data.alternateActiveTarget && count == 2 && !data.IsTimed;
        float laneWidth = _wallBounds.x / count;
        var laneSize = new Vector2(laneWidth, _wallBounds.y);

        for (int i = 0; i < count; i++)
        {
            float laneCenter = -_wallBounds.x * 0.5f + laneWidth * (i + 0.5f);
            var position = new Vector2(data.position.x, i % 2 == 0 ? data.position.y : -data.position.y);
            _targets.Add(TargetPool.Instance.SpawnTarget(_wallRoot, laneCenter, laneSize,
                position, data, i, alternate));
        }

        if (alternate) SetActiveTarget(_targets[0]);
        if (data.IsTimed)
        {
            double now = GameTime;
            ShowTimedTarget(data, now);
            PublishTimer(now);
        }
        OnSessionUpdated?.Invoke(CurrentLevelNumber, _attemptsLeft, CurrentCampaignScore);
    }

    private void SetActiveTarget(Target target)
    {
        if (_activeTarget != null) _activeTarget.SetHighlighted(false);
        _activeTarget = target;
        if (_activeTarget != null) _activeTarget.SetHighlighted(true);
    }

    private void ShowTimedTarget(LevelData data, double now)
    {
        int index = 0;
        if (data.moveMode == TargetMotion.RandomOrder && _targets.Count > 1)
        {
            // Draw uniformly from the other targets once there is a previous target.
            index = UnityEngine.Random.Range(0, _lastTargetIndex < 0 ? _targets.Count : _targets.Count - 1);
            if (_lastTargetIndex >= 0 && index >= _lastTargetIndex) index++;
        }

        Target target = _targets[index];
        if (data.moveMode == TargetMotion.Relocate)
            target.Relocate(_lastTargetIndex >= 0);

        _lastTargetIndex = index;
        _visibleTargetIndex = index;
        float openingDuration = data.VisibleDuration > 0f ? data.VisibleDuration : 3f;
        float finalDuration = data.finalVisibleDuration > 0f ? Mathf.Min(data.finalVisibleDuration, openingDuration) : openingDuration;
        float progress = IsTraining ? 0f : (AttemptsPerLevel - _attemptsLeft) / (AttemptsPerLevel - 1f);
        _exposureDuration = Mathf.Lerp(openingDuration, finalDuration, progress);
        _phaseEndsAt = now + _exposureDuration;
        target.SetVisible(true);
    }

    private void PublishTimer(double now)
    {
        if (_visibleTargetIndex < 0) return;
        float remaining = (float)(_phaseEndsAt - now);
        _targets[_visibleTargetIndex].SetCountdown(remaining / _exposureDuration);
    }

    private void ClearLevel()
    {
        SetActiveTarget(null);
        TargetPool.Instance?.ReturnAllTargets();
        _targets.Clear();
        _visibleTargetIndex = -1;
        _lastTargetIndex = -1;
        _phaseEndsAt = 0d;
    }

    private void ClearHitFeedback()
    {
        if (hitFeedbackRoot == null) return;
        foreach (Transform feedback in hitFeedbackRoot)
        {
            feedback.gameObject.SetActive(false);
            Destroy(feedback.gameObject);
        }
    }

    public bool RetryLevel()
    {
        if (!AwaitingLevelAcceptance || _wallRoot == null) return false;

        AwaitingLevelAcceptance = false;
        ClearHitFeedback();
        LoadLevel();
        return true;
    }

    public ProgressionManager.LevelReward PreviewCurrentLevelReward()
    {
        if (!AwaitingLevelAcceptance) return default;
        RunStats campaign = _acceptedStats;
        campaign.Include(_levelStats);
        return ProgressionManager.Instance?.PreviewLevelReward(CurrentLevelNumber, _levelStats, _baseScores,
            IsFinalLevel ? campaign : null) ?? default;
    }

    public bool AcceptLevel()
    {
        if (!AwaitingLevelAcceptance || _wallRoot == null) return false;

        AwaitingLevelAcceptance = false;
        _acceptedStats.Include(_levelStats);
        var reward = ProgressionManager.Instance?.CompleteLevel(CurrentLevelNumber, _levelStats, _baseScores,
            IsFinalLevel ? _acceptedStats : null, _campaignRewards.Total) ?? default;
        _campaignRewards.Include(reward.Credits);

        if (!IsFinalLevel)
        {
            _currentLevel++;
            LoadLevel();
            return true;
        }

        RunStats finalStats = _acceptedStats;
        var finalRewards = _campaignRewards;
        _running = false;
        StopSession();
        Debug.Log($"[Target] Session finished with {finalStats.Points} points.", this);
        OnSessionFinished?.Invoke(finalStats, finalRewards, reward.PreviousCampaignRecord);
        return true;
    }
}
