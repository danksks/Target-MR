using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

#if UNITY_EDITOR
// Run before XRI's simulated device lifecycle manager (-29995).
[DefaultExecutionOrder(-31000)]
#else
[DefaultExecutionOrder(-1000)]
#endif
public class QuickMenuUI : MonoBehaviour
{
    [SerializeField] private Button resetRoomButton;
    [SerializeField] private Button scanRoomButton;
    [SerializeField] private Button exitButton;
    [SerializeField] private SceneCaptureHandler sceneCapture;
    [SerializeField] private WallSelector wallSelector;

    [SerializeField] private GameObject[] panels;
    [SerializeField] private TMP_Text resultText;
    [SerializeField] private TMP_Text campaignRewardText;
    [Header("Level Results")]
    [SerializeField] private TMP_Text levelResultTitle;
    [SerializeField] private TMP_Text levelResultText;
    [SerializeField] private TMP_Text levelRewardText;
    [SerializeField] private TMP_Text nextLevelLabel;
    [SerializeField, Range(0, SessionManager.MaxLevelScore)] private int retryRecommendationThreshold = 650;

    [Header("Terminal")]
    [SerializeField] private GameObject terminalShell;
    [SerializeField] private GameObject hudGrip;

    [Header("Spatial layout (metres)")]
    [SerializeField] private Camera viewCamera;
    [SerializeField] private Rigidbody terminalBody;
    [SerializeField] private UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable terminalGrab;
    [SerializeField, Min(.25f)] private float terminalDistance = .65f;
    [SerializeField] private float terminalHeight = -.14f;
    [SerializeField, Min(.25f)] private float hudDistance = .55f;
    [SerializeField] private float hudHeight = .085f;
    [SerializeField] private float hudSideOffset = .41f;

    private Pose _terminalPose;
    private Pose _hudPose;
    private bool _hasHudPose;
    private bool _showingHud;

    [Header("Navigation")]
    [SerializeField] private TMP_Text playLabel;
    [SerializeField] private TMP_Text confirmationText;
    [SerializeField] private TMP_Text confirmLabel;
    [SerializeField] private Button developerDiagnosticsButton;
    [SerializeField] private InputAction pauseAction = new("Pause", InputActionType.Button);

    private string _currentPanel;
    private string _settingsBackPanel = "MainMenu";
    private string _collectionBackPanel = "MainMenu";
    private string _calibrationBackPanel = "MainMenu";
    private bool _playAfterCalibration;
    private SessionMode _modeAfterCalibration;
    private bool _handsAfterCalibration;
    [SerializeField] private TMP_Text endSessionLabel;
    private string _confirmationBackPanel;
    private bool _resumeOnCancel;
    private System.Action _pendingConfirmation;

    private bool HasSession => _session != null && _session.IsRunning;

    [Header("Controller Hand Visuals")]
    [SerializeField] private GameObject[] controllerHands;
    [SerializeField] private bool showControllerHandsInMR;

    private string _achievementNotice;

    [Header("Status Colors")]
    [SerializeField] private Color accent = new Color32(101, 231, 244, 255);
    [SerializeField] private Color success = new Color32(137, 231, 171, 255);
    [SerializeField] private Color muted = new Color32(178, 193, 205, 255);

    [Header("Panel components")]
    [SerializeField] private CollectionUI collectionUI;
    [SerializeField] private ProfileUI profileUI;
    [SerializeField] private SettingsUI settingsUI;
    [SerializeField] private TMP_Text[] levelSummary;
    [SerializeField] private TMP_Text[] campaignSummary;
    [SerializeField] private GameObject levelDetails;
    [SerializeField] private GameObject campaignDetails;
    [SerializeField] private TMP_Text levelDetailsLabel;
    [SerializeField] private TMP_Text campaignDetailsLabel;
    [SerializeField] private TMP_Text levelAdvice;
    private SessionManager _session;
    private ProgressionManager _progression;
    private bool _showingSession;
#if UNITY_EDITOR
    public enum PlayMode
    {
        EditorSimulation,
        HeadsetTest,
        MRMode
    }

    private const string EditorPlayModeKey = "Target.EditorPlayMode";

    public static PlayMode EditorPlayMode
    {
        get => (PlayMode)UnityEditor.EditorPrefs.GetInt(EditorPlayModeKey, (int)PlayMode.EditorSimulation);
        set => UnityEditor.EditorPrefs.SetInt(EditorPlayModeKey, (int)value);
    }

    [Header("Editor XR")]
    [SerializeField] private GameObject testEnvironment;
    [SerializeField] private GameObject interactionSimulator;
    [SerializeField] private Camera xrCamera;

    private Transform _testRange;
    private bool _testReady;
    private UnityEngine.XR.Management.XRManagerSettings _ownedManager;
    public bool UsesLink => EditorPlayMode != PlayMode.EditorSimulation;
    public string TestModeLabel => EditorPlayMode == PlayMode.HeadsetTest ? "Headset Test" : "Editor Simulation";
#endif

    private void Awake()
    {
#if UNITY_EDITOR
        var manager = UnityEngine.XR.Management.XRGeneralSettings.Instance?.Manager;
        bool simulation = EditorPlayMode == PlayMode.EditorSimulation;
        bool loaderAlreadyActive = manager != null && manager.activeLoader != null;
        bool useTestRange = EditorPlayMode != PlayMode.MRMode && !(simulation && loaderAlreadyActive);

        _testRange = null;
        _testReady = simulation && useTestRange;
        if (interactionSimulator != null)
            interactionSimulator.SetActive(simulation && useTestRange);
        if (testEnvironment != null)
        {
            testEnvironment.SetActive(useTestRange);
            if (useTestRange)
                _testRange = testEnvironment.transform.Find("EditorRange/PlayArea");
        }

        if (scanRoomButton != null)
            scanRoomButton.gameObject.SetActive(EditorPlayMode == PlayMode.MRMode);
        if (sceneCapture != null)
            sceneCapture.PrepareEditorMode(simulation
                ? (loaderAlreadyActive ? "Simulation disabled: another XR loader is active." : "Editor Simulation: use the test range.")
                : "Starting OpenXR. Enter Quest Link on the headset before Play.");

        SetEditorPassthrough(false);
#endif
        bool showHands = showControllerHandsInMR;
#if UNITY_EDITOR
        showHands |= EditorPlayMode != PlayMode.MRMode;
#endif
        foreach (var hand in controllerHands)
            if (hand != null) hand.SetActive(showHands);

        if (developerDiagnosticsButton != null)
            developerDiagnosticsButton.gameObject.SetActive(Application.isEditor || Debug.isDebugBuild);
        _showingSession = false;
        _pendingConfirmation = null;
        _currentPanel = null;
        _hasHudPose = false;
        _showingHud = false;
        ShowPanel("MainMenu");
    }

    private void Start()
    {
#if UNITY_EDITOR
        // The simulated HMD starts at local zero. Use the XR Origin's authored eye height.
        if (!UsesLink && _testRange != null && xrCamera != null &&
            xrCamera.GetComponentInParent<Unity.XR.CoreUtils.XROrigin>() is { } origin &&
            origin.CameraFloorOffsetObject != null)
        {
            Transform trackingSpace = origin.CameraFloorOffsetObject.transform;
            Vector3 offset = trackingSpace.localPosition;
            offset.y = origin.CameraYOffset;
            trackingSpace.localPosition = offset;
        }
#endif
        _session = SessionManager.Instance;
        _progression = ProgressionManager.Instance;
        SubscribeSession();
        SubscribeProgression();
        settingsUI.Initialize();
        StartCoroutine(PlaceTerminal());
#if UNITY_EDITOR
        if (UsesLink) StartCoroutine(StartLink());
#endif
    }

    private void OnEnable()
    {
        if (resetRoomButton != null) resetRoomButton.onClick.AddListener(EndCampaign);
        if (wallSelector != null) wallSelector.OnWallReady += WallReady;
        pauseAction.performed += OnPausePressed;
        pauseAction.Enable();
        if (scanRoomButton != null) scanRoomButton.onClick.AddListener(ScanRoom);
        if (exitButton != null) exitButton.onClick.AddListener(Exit);
        SubscribeSession();
        SubscribeProgression();
    }

    private void OnDisable()
    {
        if (resetRoomButton != null) resetRoomButton.onClick.RemoveListener(EndCampaign);
        if (wallSelector != null) wallSelector.OnWallReady -= WallReady;
        pauseAction.performed -= OnPausePressed;
        pauseAction.Disable();
        if (scanRoomButton != null) scanRoomButton.onClick.RemoveListener(ScanRoom);
        if (exitButton != null) exitButton.onClick.RemoveListener(Exit);
        UnsubscribeSession();
        UnsubscribeProgression();
    }

    private void SubscribeSession()
    {
        if (_session == null) return;
        UnsubscribeSession();
        _session.OnSessionUpdated += ShowSession;
        _session.OnLevelCompleted += ShowLevelResults;
        _session.OnSessionFinished += ShowResults;
        _session.OnSessionStopped += SessionStopped;
    }

    private void UnsubscribeSession()
    {
        if (_session == null) return;
        _session.OnSessionUpdated -= ShowSession;
        _session.OnLevelCompleted -= ShowLevelResults;
        _session.OnSessionFinished -= ShowResults;
        _session.OnSessionStopped -= SessionStopped;
    }

    private void SubscribeProgression()
    {
        if (_progression == null) return;
        UnsubscribeProgression();
        _progression.OnAchievementUnlocked += AchievementUnlocked;
    }

    private void UnsubscribeProgression()
    {
        if (_progression != null) _progression.OnAchievementUnlocked -= AchievementUnlocked;
    }

    public void OpenPanel(string panelName)
    {
        if (_pendingConfirmation != null) return;
        if (panelName == "Calibration")
        {
            Calibrate();
            return;
        }

        if (HasSession && panelName != "GameHUD" && !_session.SetPaused(true)) return;
        if (panelName == "Settings" && _currentPanel != "Settings")
            _settingsBackPanel = _currentPanel == "Pause" ? "Pause" : "MainMenu";

        if (panelName == "Shop" && _currentPanel != "Shop")
            _collectionBackPanel = _currentPanel == "Achievements" ? "Achievements" : "MainMenu";

        ShowPanel(panelName);
    }

    public void BackFromCollection() => OpenPanel(_collectionBackPanel);

    private void ShowPanel(string panelName)
    {
        if (_currentPanel == "Calibration" && panelName != "Calibration")
        {
            sceneCapture?.CloseCalibration();
            if (wallSelector != null && wallSelector.IsAnchoring) wallSelector.ResetSelection();
        }

        SwitchSpatialMode(panelName == "GameHUD");
        _currentPanel = panelName;
        if (terminalShell != null) terminalShell.SetActive(panelName != "GameHUD");
        if (hudGrip != null) hudGrip.SetActive(panelName == "GameHUD");
        if (wallSelector != null) wallSelector.SelectionEnabled = panelName == "Calibration";
        foreach (var panel in panels)
            if (panel != null) panel.SetActive(panel.name == panelName);

        if (panelName == "MainMenu" && playLabel != null)
            playLabel.text = !HasSession ? "Play" : "Continue";
        if (panelName == "Pause" && endSessionLabel != null)
            endSessionLabel.text = _session.IsTraining ? "Back to training" : "End run";
        if (panelName == "Shop") collectionUI.Show();
        if (_progression != null && panelName is ("MainMenu" or "Achievements")) profileUI.Refresh();
        if (panelName == "Settings") settingsUI.Refresh();
    }

    private System.Collections.IEnumerator PlaceTerminal()
    {
        if (viewCamera == null || terminalBody == null) yield break;
        var authored = new Pose(terminalBody.transform.position, terminalBody.transform.rotation);
        yield return null;
#if UNITY_EDITOR
        bool waitForHead = UsesLink;
#else
        bool waitForHead = true;
#endif
        if (waitForHead)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 7d;
            while (!HasTrackedHead())
            {
                if (Time.realtimeSinceStartupAsDouble >= deadline) yield break;
                yield return null;
            }
            yield return null;
        }

        if (!_showingHud && (terminalGrab == null || !terminalGrab.isSelected) &&
            (terminalBody.transform.position - authored.position).sqrMagnitude < .000025f &&
            Quaternion.Angle(terminalBody.transform.rotation, authored.rotation) < .5f)
            MoveTerminal(PoseFromHead(terminalDistance, terminalHeight, 0f));
    }

    private static bool HasTrackedHead()
    {
        var head = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.Head);
        return head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked, out bool tracked) && tracked &&
            head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.devicePosition, out _);
    }

    private Pose PoseFromHead(float distance, float height, float side)
    {
        Transform head = viewCamera.transform;
        Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < .01f) forward = Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        return new Pose(head.position + forward * distance + Vector3.up * height + right * side,
            Quaternion.LookRotation(forward, Vector3.up));
    }

    private void SwitchSpatialMode(bool hud)
    {
        if (_showingHud == hud || terminalBody == null || viewCamera == null) return;
        var current = new Pose(terminalBody.transform.position, terminalBody.transform.rotation);

        if (hud)
        {
            _terminalPose = current;
            if (!_hasHudPose)
            {
                _hudPose = PoseFromHead(hudDistance, hudHeight, hudSideOffset);
                _hasHudPose = true;
            }
        }
        else
            _hudPose = current;

        _showingHud = hud;
        if (terminalGrab != null && terminalGrab.isSelected)
            terminalGrab.interactionManager.CancelInteractableSelection((UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable)terminalGrab);

        MoveTerminal(hud ? _hudPose : _terminalPose);
    }

    private void MoveTerminal(Pose pose)
    {
        terminalBody.transform.SetPositionAndRotation(pose.position, pose.rotation);
        terminalBody.position = pose.position;
        terminalBody.rotation = pose.rotation;
    }

    public void Play()
    {
        if (_pendingConfirmation != null) return;
        if (!HasSession)
            StartCampaign();
        else if (_session.AwaitingLevelAcceptance)
            ShowLevelResults();
        else if (_session.SetPaused(false))
            ShowPanel("GameHUD");
    }

    private void StartCampaign() => StartMode(SessionMode.Campaign);

    public void StartTraining(int mode)
    {
        if (mode is >= (int)SessionMode.Tutorial and <= (int)SessionMode.Reaction)
            RequestTraining((SessionMode)mode, false);
    }

    public void StartHandTutorial() => RequestTraining(SessionMode.Tutorial, true);

    private void RequestTraining(SessionMode mode, bool hands)
    {
        if (_currentPanel is not ("Training" or "TutorialSetup") || _pendingConfirmation != null) return;
        if (HasSession)
        {
            string run = _session.IsTraining ? "practice" : "run";
            AskConfirmation($"End {run}?", $"The current {run} will end.", "Start training", () => StartMode(mode, hands));
        }
        else
            StartMode(mode, hands);
    }

    private void StartMode(SessionMode mode, bool hands = false)
    {
#if UNITY_EDITOR
        if (_testRange != null && _testReady && _session != null)
        {
            wallSelector.ResetSelection();
            _session.StartEditorSimulation(_testRange, new Vector2(2.4f, 1.35f), mode, hands);
            return;
        }
#endif
        if (wallSelector.TryRestartSession(mode, hands)) return;

        if (HasSession) _session.StopSession();
        _modeAfterCalibration = mode;
        _handsAfterCalibration = hands;
        OpenCalibration(mode == SessionMode.Campaign ? "MainMenu" : mode == SessionMode.Tutorial ? "TutorialSetup" : "Training", true);
    }

    private void OpenCalibration(string backPanel, bool playAfterCalibration)
    {
        _calibrationBackPanel = backPanel;
        _playAfterCalibration = playAfterCalibration;
        ShowPanel("Calibration");
        sceneCapture?.OpenCalibration(playAfterCalibration);
    }

    private void WallReady()
    {
        if (_currentPanel != "Calibration") return;
        if (_playAfterCalibration)
            wallSelector.TryRestartSession(_modeAfterCalibration, _handsAfterCalibration);
        else
            ShowPanel(_calibrationBackPanel);
    }

    private void OnPausePressed(InputAction.CallbackContext context) => TogglePause();

    public void TogglePause()
    {
        if (!HasSession || _pendingConfirmation != null) return;
        if (_session.AwaitingLevelAcceptance)
        {
            if (_currentPanel != "LevelResults") ShowLevelResults();
            return;
        }
        if (_currentPanel == "Pause")
            Play();
        else if (_session.SetPaused(true))
            ShowPanel("Pause");
    }

    public void Restart()
    {
        if (!HasSession)
        {
            Play();
            return;
        }

        SessionMode mode = _session.Mode;
        bool hands = _session.TutorialUsesHands;
        AskConfirmation(_session.IsTraining ? "Restart practice?" : "Restart this run?",
            "Current progress will be lost.", "Restart", () => StartMode(mode, hands));
    }

    public void EndCampaign()
    {
        if (!HasSession) return;
        if (_session.IsTraining)
        {
            _session.StopSession();
            ShowPanel("Training");
            return;
        }
        AskConfirmation("End this run?", "You keep any rewards already earned.", "End run", () =>
        {
            _session.StopSession();
            ShowPanel("MainMenu");
        });
    }

    public void AdvanceTutorial()
    {
        if (_currentPanel != "GameHUD" || !HasSession || !_session.IsTutorial) return;
        if (_session.TutorialStep == 5)
            EndCampaign();
        else
            _session.AdvanceTutorial();
    }

    public void Calibrate()
    {
        void Recalibrate()
        {
            wallSelector.ResetSelection();
            OpenCalibration("Settings", false);
        }

        if (HasSession)
            AskConfirmation("Recalibrate?", "Recalibrating ends the current run.", "Recalibrate", Recalibrate);
        else
            Recalibrate();
    }

    public void BackFromSettings() => OpenPanel(HasSession ? _settingsBackPanel : "MainMenu");
    public void BackFromCalibration() => ShowPanel(_calibrationBackPanel);

    public void ResetProgress()
    {
        string message = HasSession
            ? "This will end the current session and clear your Credits, records, statistics, history, purchases and achievements."
            : "This will clear your Credits, records, statistics, history, purchases and achievements.";
        AskConfirmation("Reset progress?", message, "Reset progress", () =>
        {
            if (HasSession) _session.StopSession();
            if (_progression != null) _progression.ResetProgress();
            ShowPanel("Settings");
        });
    }

    private void AskConfirmation(string title, string message, string actionLabel, System.Action action)
    {
        if (_pendingConfirmation != null) return;
        bool wasPlaying = HasSession && !_session.IsPaused;
        if (HasSession && !_session.SetPaused(true)) return;

        _confirmationBackPanel = _currentPanel;
        _resumeOnCancel = wasPlaying && _currentPanel == "GameHUD";
        _pendingConfirmation = action;
        confirmationText.text = $"<b>{title}</b>\n<size=75%>{message}</size>";
        confirmLabel.text = actionLabel;
        ShowPanel("Confirm");
    }

    public void AcceptConfirmation()
    {
        var action = _pendingConfirmation;
        _pendingConfirmation = null;
        action?.Invoke();
    }

    public void CancelConfirmation()
    {
        if (_pendingConfirmation == null) return;
        _pendingConfirmation = null;
        if (_resumeOnCancel && HasSession) _session.SetPaused(false);
        ShowPanel(_confirmationBackPanel == "Pause" && !HasSession ? "MainMenu" : _confirmationBackPanel);
    }

    private void AchievementUnlocked(string names) => _achievementNotice = names;

    public void ToggleResultDetails()
    {
        if (_currentPanel == "LevelResults")
            SetDetails(levelDetails, levelDetailsLabel, !levelDetails.activeSelf);
        else if (_currentPanel == "Results")
            SetDetails(campaignDetails, campaignDetailsLabel, !campaignDetails.activeSelf);
    }

    private static void SetDetails(GameObject details, TMP_Text label, bool visible)
    {
        details.SetActive(visible);
        label.text = visible ? "Hide details" : "Details";
    }

    private static string Colored(string value, Color color) =>
        $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>{value}</color>";

    private void ShowSession(int level, int attempts, int score)
    {
        if (_showingSession) return;
        _showingSession = true;
        ShowPanel("GameHUD");
    }

    private void SessionStopped()
    {
        _showingSession = false;
        if (_currentPanel is "Pause" or "GameHUD" or "LevelResults")
            ShowPanel("MainMenu");
        else if (_currentPanel == "MainMenu" && playLabel != null)
            playLabel.text = "Play";
    }

    private void ShowLevelResults()
    {
        RunStats stats = _session.CurrentLevelStats;
        levelResultTitle.text = $"Level {_session.CurrentLevelNumber:00}  ·  {_session.CurrentLevelName}";
        levelAdvice.text = stats.Points < retryRecommendationThreshold ? "Retry recommended" : "";
        var reward = _session.PreviewCurrentLevelReward();
        SetSummary(levelSummary, stats, reward.Credits);
        levelResultText.text = $"{FormatStats(stats, SessionManager.MaxLevelScore)}\nRun score<pos=56%><b>{_session.CurrentCampaignScore:N0}</b>";
        levelRewardText.text = FormatRewards(reward.PreviousLevelRecord, stats.Points, reward.Credits, false);
        nextLevelLabel.text = _session.IsFinalLevel ? "Finish" : "Next";
        SetDetails(levelDetails, levelDetailsLabel, false);
        ShowPanel("LevelResults");
    }

    private static void SetSummary(TMP_Text[] values, RunStats stats, ProgressionManager.RewardBreakdown rewards)
    {
        values[0].text = stats.Points.ToString("N0");
        values[1].text = stats.Accuracy.ToString("P0");
        values[2].text = $"+{rewards.Total:N0} CR";
    }

    private static string FormatStats(RunStats stats, int maxScore) =>
        $"Score<pos=56%><b>{stats.Points:N0} / {maxScore:N0}</b>\n" +
        $"Hits / Misses<pos=56%><b>{stats.Hits} / {stats.Misses}</b>\n" +
        $"Timeouts / Center hits<pos=56%><b>{stats.Timeouts} / {stats.Centers}</b>\n" +
        $"Hit Rate / Accuracy<pos=56%><b>{stats.HitRate:P0} / {stats.Accuracy:P1}</b>\n" +
        $"Best streak<pos=56%><b>{stats.BestStreak}</b>";

    public void RetryLevel()
    {
        if (_currentPanel == "LevelResults" && _session.RetryLevel())
            ShowPanel("GameHUD");
    }

    public void AcceptLevel()
    {
        _achievementNotice = null;
        if (_currentPanel == "LevelResults" && _session.AcceptLevel() && HasSession)
            ShowPanel("GameHUD");
    }

    private void ShowResults(RunStats stats, ProgressionManager.RewardBreakdown rewards, int? previousRecord)
    {
        _showingSession = false;
        SetSummary(campaignSummary, stats, rewards);
        resultText.text = FormatStats(stats, SessionManager.MaxCampaignScore) +
            (_achievementNotice == null ? "" : $"\n{Colored($"Unlocked · {_achievementNotice}", success)}");
        campaignRewardText.text = FormatRewards(previousRecord, stats.Points, rewards, true);
        SetDetails(campaignDetails, campaignDetailsLabel, false);
        ShowPanel("Results");
    }

    private string FormatRewards(int? previousRecord, int score, ProgressionManager.RewardBreakdown rewards, bool credited)
    {
        string previous = previousRecord.HasValue ? $"{previousRecord.Value:N0} pts" : "None";
        var text = new StringBuilder($"Previous best<pos=56%><b>{previous}</b>");
        if (!previousRecord.HasValue || score > previousRecord.Value)
        {
            string label = previousRecord.HasValue ? "New record" : "First record";
            text.Append('\n').Append(Colored($"{label}<pos=56%><b>{score:N0} pts</b>", success));
        }

        text.Append($"\nScore reward<pos=56%><b>+{rewards.ScoreConversion:N0} CR</b>");
        AppendReward(text, "First completion", rewards.FirstClear);
        AppendReward(text, "Record bonus", rewards.ImprovedLevelRecord);
        AppendReward(text, "Run completion", rewards.CampaignCompletion);
        if (credited && _progression != null)
            text.Append($"\nBalance<pos=56%><b>{_progression.Credits:N0} CR</b>");
        return text.ToString();
    }

    private static void AppendReward(StringBuilder text, string label, int credits)
    {
        if (credits > 0) text.Append($"\n{label}<pos=56%><b>+{credits:N0} CR</b>");
    }

    private void ScanRoom()
    {
        void BeginScan()
        {
            if (_currentPanel != "Calibration") OpenCalibration("MainMenu", false);
            sceneCapture.RequestSceneCapture();
        }

        if (HasSession)
            AskConfirmation("Scan room?", "Scanning ends the current run.", "Scan room", BeginScan);
        else
            BeginScan();
    }

#if UNITY_EDITOR
    private System.Collections.IEnumerator StartLink()
    {
        // XR Management requires the graphics system to finish Start before manual initialization.
        yield return null;
        var manager = UnityEngine.XR.Management.XRGeneralSettings.Instance?.Manager;
        if (manager == null)
        {
            sceneCapture?.SetEditorStatus("Windows OpenXR settings are unavailable.");
            yield break;
        }

        if (manager.activeLoader == null)
        {
            _ownedManager = manager;
            UnityEditor.EditorApplication.playModeStateChanged += StopLinkOnExit;
            manager.InitializeLoaderSync();
            if (manager.activeLoader is UnityEngine.XR.OpenXR.OpenXRLoader)
                manager.StartSubsystems();
        }

        if (manager.activeLoader is not UnityEngine.XR.OpenXR.OpenXRLoader loader)
        {
            sceneCapture?.SetEditorStatus("OpenXR did not start. Enter Quest Link and check the active Windows OpenXR runtime.");
            yield break;
        }

        // Let OpenXR start rendering before accepting a session from the menu.
        var display = loader.GetLoadedSubsystem<UnityEngine.XR.XRDisplaySubsystem>();
        float deadline = Time.realtimeSinceStartup + 5f;
        while (display != null && !display.running && Time.realtimeSinceStartup < deadline)
            yield return null;
        if (display == null || !display.running)
        {
            sceneCapture?.SetEditorStatus("OpenXR display is not running. Check Quest Link and restart Play Mode.");
            yield break;
        }

        bool passthrough = loader.GetLoadedSubsystem<UnityEngine.XR.ARSubsystems.XRCameraSubsystem>() != null;
        SetEditorPassthrough(passthrough);
        if (passthrough)
        {
            yield return null;
            var cameraSubsystem = loader.GetLoadedSubsystem<UnityEngine.XR.ARSubsystems.XRCameraSubsystem>();
            passthrough = cameraSubsystem != null && cameraSubsystem.running;
            if (!passthrough) SetEditorPassthrough(false);
        }
        sceneCapture?.StartEditorLink(loader, EditorPlayMode == PlayMode.MRMode, passthrough);
        _testReady = _testRange != null;
    }

    private void SetEditorPassthrough(bool enabled)
    {
        if (xrCamera == null) return;
        if (xrCamera.TryGetComponent<UnityEngine.XR.ARFoundation.ARCameraManager>(out var cameraManager))
            cameraManager.enabled = enabled;
        var color = xrCamera.backgroundColor;
        color.a = enabled ? 0f : 1f;
        xrCamera.backgroundColor = color;
    }

    private void StopLinkOnExit(UnityEditor.PlayModeStateChange state)
    {
        if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode) OnDestroy();
    }

    private void OnDestroy()
    {
        UnityEditor.EditorApplication.playModeStateChanged -= StopLinkOnExit;
        if (_ownedManager != null && _ownedManager.isInitializationComplete)
            _ownedManager.DeinitializeLoader();
        _ownedManager = null;
    }
#endif

    private void Exit()
    {
        if (HasSession)
            AskConfirmation("Exit Target?", "This ends the current run.", "Exit", Quit);
        else
            Quit();
    }

    private void Quit()
    {
        wallSelector.ResetSelection();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
