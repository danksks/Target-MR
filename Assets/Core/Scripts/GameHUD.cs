using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class GameHUD : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI statusText;
    [SerializeField] private TextMeshProUGUI achievementText;

    [SerializeField] private TMP_Text levelText;
    [SerializeField] private TMP_Text attemptsText;
    [SerializeField] private TMP_Text levelCaption;
    [SerializeField] private TMP_Text attemptsCaption;
    [SerializeField] private TMP_Text contextText;
    [SerializeField] private TMP_Text comboText;
    [SerializeField] private Image[] comboSegments;
    [SerializeField] private Color comboIdle = new Color32(57, 78, 89, 255);
    [SerializeField] private Color comboProgress = new Color32(101, 231, 244, 255);
    [SerializeField] private Color comboBoost = new Color32(139, 236, 177, 255);
    [SerializeField] private Color comboMaximum = new Color32(255, 193, 104, 255);
    [SerializeField] private TMP_Text hintText;
    [SerializeField] private PistolShooter pistol;
    [SerializeField] private TMP_Text tutorialHint;
    [SerializeField] private Button tutorialAction;
    [SerializeField] private TMP_Text tutorialActionLabel;

    private SessionManager _session;
    private ProgressionManager _progression;

    private void Start()
    {
        _session = SessionManager.Instance;
        _progression = ProgressionManager.Instance;
        Subscribe();
        RefreshSession();
    }

    private void OnEnable()
    {
        Subscribe();
        RefreshSession();
    }

    private void RefreshSession()
    {
        if (_session != null && _session.IsRunning)
            UpdateSession(_session.CurrentLevelNumber, _session.AttemptsLeft, _session.CurrentCampaignScore);
        else
            ShowIdle();
    }

    private void Update()
    {
        if (_session == null || !_session.IsTutorial || _session.IsPaused || _session.IsWallTrackingLost || !pistol) return;
        if (pistol.IsHeld) _session.SetTutorialInput(pistol.IsHeldWithHands);
        if ((_session.TutorialStep == 0 && pistol.IsHeld) || (_session.TutorialStep == 4 && !pistol.IsHeld))
            _session.AdvanceTutorial();
    }

    private void OnDisable()
    {
        Unsubscribe();
        ClearAchievement();
    }

    private void Unsubscribe()
    {
        if (_session != null)
        {
            _session.OnSessionUpdated -= UpdateSession;
            _session.OnSessionStopped -= ShowIdle;
        }

        if (_progression != null)
            _progression.OnAchievementUnlocked -= ShowAchievement;
    }

    private void Subscribe()
    {
        Unsubscribe();
        if (_session != null)
        {
            _session.OnSessionUpdated += UpdateSession;
            _session.OnSessionStopped += ShowIdle;
        }

        if (_progression != null)
            _progression.OnAchievementUnlocked += ShowAchievement;
    }

    private void ShowIdle()
    {
        UpdateTutorial(false);
        if (contextText) contextText.gameObject.SetActive(false);
        UpdateCombo(0, 1f);
        if (hintText) hintText.text = "";
        UpdateMetrics("—", "—", "—", false);
        ClearAchievement();
    }

    private void UpdateSession(int level, int attempts, int score)
    {
        bool training = _session.IsTraining;
        if (contextText)
        {
            contextText.text = _session.CurrentLevelName;
            contextText.gameObject.SetActive(training);
        }
        UpdateCombo(_session.ComboStreak, _session.ComboMultiplier);
        if (hintText)
            hintText.text = _session.IsWallTrackingLost ? "Tracking lost. Look at the wall." :
                _session.IsAlternating ? "Aim at the highlighted target" : "";
        UpdateTutorial(_session.IsTutorial);

        RunStats stats = _session.CurrentLevelStats;
        UpdateMetrics(training ? stats.HitRate.ToString("P0") : $"{level:00}/{SessionManager.CampaignLevelCount}",
            score.ToString("N0"), training ? stats.Accuracy.ToString("P0") : attempts.ToString(), training);
    }

    private void UpdateTutorial(bool active)
    {
        if (tutorialHint) tutorialHint.transform.parent.gameObject.SetActive(active);
        if (tutorialAction) tutorialAction.gameObject.SetActive(active);
        if (!active || !tutorialHint || !tutorialActionLabel) return;

        bool hands = _session.TutorialUsesHands;
        int step = _session.TutorialStep;
        string instruction = step switch
        {
            0 => hands ? "Pinch or Poke buttons. To Grab, extend your thumb and index finger and curl the rest."
                : "Point at buttons and press Trigger. Use Grip at the stand to pick up the pistol.",
            1 => hands ? "Curl your index finger to Shoot. Straighten it for Ready. Center to edge: 100, 75, 50, 25."
                : "Aim at a ring and press Trigger. Center to edge: 100, 75, 50, 25.",
            2 => "Hit 75 or 100 in a row. Three hits give ×1.5. Five give ×2.",
            3 => "Hit before the bar runs out. One shot per appearance.",
            4 => hands ? "Open your palm to Release and return the pistol to its stand."
                : "Release Grip to return the pistol to its stand.",
            _ => "Use Pause to take a break. In a run, confirm each level to earn credits."
        };
        tutorialHint.text = $"<b>Tutorial {step + 1}/6</b>\n{instruction}";
        tutorialActionLabel.text = step == 5 ? "Finish" : "Skip step";
    }

    private void UpdateCombo(int streak, float multiplier)
    {
        Color color = multiplier >= 2f ? comboMaximum : multiplier >= 1.5f ? comboBoost : comboProgress;
        string factor = multiplier >= 2f ? "×2" : multiplier >= 1.5f ? "×1.5" : "×1";
        if (comboText)
        {
            comboText.text = factor;
            comboText.color = color;
        }

        if (comboSegments == null) return;
        for (int i = 0; i < comboSegments.Length; i++)
            comboSegments[i].color = i < streak ? color : comboIdle;
    }

    private void UpdateMetrics(string level, string score, string attempts, bool training)
    {
        if (levelCaption) levelCaption.text = training ? "Hit Rate" : "Level";
        if (attemptsCaption) attemptsCaption.text = training ? "Accuracy" : "Attempts";
        if (levelText) levelText.text = level;
        if (statusText) statusText.text = score;
        if (attemptsText) attemptsText.text = attempts;
    }

    private void ShowAchievement(string name)
    {
        if (!achievementText) return;
        achievementText.text = $"Unlocked · {name}";
        CancelInvoke(nameof(ClearAchievement));
        Invoke(nameof(ClearAchievement), 4f);
    }

    private void ClearAchievement()
    {
        CancelInvoke(nameof(ClearAchievement));
        if (achievementText) achievementText.text = "";
    }
}
