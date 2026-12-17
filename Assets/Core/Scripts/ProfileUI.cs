using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class ProfileUI : MonoBehaviour
{
    private enum Tab { Overview, Stats, Records, Achievements }
    [SerializeField] private ProgressionManager _progression;
    [SerializeField] private SessionManager _session;
    [SerializeField] private TargetAudio targetAudio;
    [SerializeField] private GameObject profilePanel;
    [SerializeField] private GameObject overviewPanel;
    [SerializeField] private TMP_Text[] mainValues;
    [SerializeField] private TMP_Text[] overviewValues;
    [SerializeField] private TMP_Text mainPending;
    [SerializeField] private TMP_Text overviewPending;
    [SerializeField] private TMP_Text[] achievementCards;
    [SerializeField] private Button[] achievementClaims;
    [SerializeField] private TMP_Text profileButtonLabel;
    [SerializeField] private TMP_Text achievementsTabLabel;
    [SerializeField] private TMP_Text achievementBalance;
    [SerializeField] private Button[] profileTabs;
    [SerializeField] private GameObject statsPanel;
    [SerializeField] private GameObject recordsPanel;
    [SerializeField] private TMP_Text[] statValues;
    [SerializeField] private TMP_Text[] recordNames;
    [SerializeField] private TMP_Text[] recordValues;
    [SerializeField] private TMP_Text profileRight;
    [SerializeField] private TMP_Text profileTitle;
    [SerializeField] private Color accent = new(0.40f, 0.91f, 0.96f);
    [SerializeField] private Color success = new(0.54f, 0.91f, 0.67f);
    [SerializeField] private Color muted = new(0.70f, 0.76f, 0.80f);
    private Tab _profileTab;

    private void OnEnable()
    {
        _progression.OnBalanceChanged += BalanceChanged;
        _progression.OnAchievementUnlocked += AchievementUnlocked;
        _progression.OnProgressReset += Refresh;
    }

    private void Start() => Refresh();

    private void OnDisable()
    {
        _progression.OnBalanceChanged -= BalanceChanged;
        _progression.OnAchievementUnlocked -= AchievementUnlocked;
        _progression.OnProgressReset -= Refresh;
    }

    private void BalanceChanged(int _) => Refresh();
    private void AchievementUnlocked(string _) => Refresh();

    public void SelectProfileTab(int index)
    {
        if (!profilePanel.activeSelf || index < 0 || index >= profileTabs.Length) return;
        _profileTab = (Tab)index;
        Refresh();
    }

    public void Refresh()
    {
        RunStats stats = _progression.LifetimeStats;
        string best = _progression.GetCampaignRecord()?.ToString("N0") ?? "—";
        string credits = $"{_progression.Credits:N0} CR";
        string achievements = $"{_progression.UnlockedAchievementCount}/{_progression.AchievementCount}";
        string accuracy = stats.Attempts == 0 ? "—" : stats.Accuracy.ToString("P0");
        int pending = _progression.PendingAchievementCount;
        SetSummary(mainValues, mainPending, best, credits, achievements, accuracy, pending);
        SetSummary(overviewValues, overviewPending, best, credits, achievements, accuracy, pending);
        string count = pending == 0 ? "" : $"  <size=78%>{Colored(pending.ToString(), accent)}</size>";
        profileButtonLabel.text = "Profile" + count;
        achievementsTabLabel.text = "Achievements" + count;
        if (!profilePanel.activeSelf) return;

        bool showAchievements = _profileTab == Tab.Achievements;
        overviewPanel.SetActive(_profileTab == Tab.Overview);
        achievementBalance.gameObject.SetActive(showAchievements);
        achievementBalance.text = $"Credits  <b>{_progression.Credits:N0} CR</b>";
        profileTitle.text = showAchievements ? $"Profile  ·  {achievements}" : "Profile";
        for (int i = 0; i < profileTabs.Length; i++)
            profileTabs[i].interactable = i != (int)_profileTab;

        statsPanel.SetActive(_profileTab == Tab.Stats);
        recordsPanel.SetActive(_profileTab == Tab.Records);
        if (_profileTab == Tab.Stats) RefreshStats();
        if (_profileTab == Tab.Records) RefreshProfileRecords();
        for (int i = 0; i < achievementCards.Length; i++)
        {
            var state = _progression.GetAchievementState(i);
            bool unlocked = state != ProgressionManager.AchievementState.Locked;
            var card = achievementCards[i];
            card.transform.parent.gameObject.SetActive(showAchievements);
            if (!showAchievements) continue;
            string status = unlocked ? state.ToString() : $"Locked  {_progression.GetLockedAchievementProgress(i)}";
            string requirement = Colored(_progression.GetAchievementRequirement(i), muted);
            card.text = $"<b>{_progression.GetAchievementName(i)}</b>  <size=85%>{Colored(status, unlocked ? success : muted)}  ·  +{_progression.GetAchievementCredits(i)} CR</size>\n<size=90%>{requirement}</size>";
            if (i < achievementClaims.Length && achievementClaims[i] != null)
                achievementClaims[i].gameObject.SetActive(state == ProgressionManager.AchievementState.Unlocked);
            if (card.transform.parent.TryGetComponent<Image>(out var surface))
                surface.color = unlocked ? new Color32(24, 53, 46, 255) : new Color32(23, 35, 46, 255);
        }
    }

    private static void SetSummary(TMP_Text[] values, TMP_Text pendingLabel, string best, string credits,
        string achievements, string accuracy, int pending)
    {
        values[0].text = best;
        values[1].text = credits;
        values[2].text = achievements;
        values[3].text = accuracy;
        pendingLabel.text = pending.ToString();
        pendingLabel.transform.parent.gameObject.SetActive(pending > 0);
    }

    private void RefreshStats()
    {
        RunStats stats = _progression.LifetimeStats;
        statValues[0].text = stats.Attempts == 0 ? "—" : stats.Accuracy.ToString("P1");
        statValues[1].text = stats.Attempts == 0 ? "—" : stats.HitRate.ToString("P1");
        statValues[2].text = stats.Attempts.ToString("N0");
        statValues[3].text = stats.Hits.ToString("N0");
        statValues[4].text = stats.Misses.ToString("N0");
        statValues[5].text = stats.Timeouts.ToString("N0");
        statValues[6].text = stats.Centers.ToString("N0");
        statValues[7].text = stats.BestStreak.ToString("N0");
        statValues[8].text = _progression.CompletedCampaigns.ToString("N0");

        var history = new StringBuilder();
        foreach (var entry in _progression.CampaignHistory)
        {
            string date = System.DateTimeOffset.TryParse(entry.CompletedUtc, out var completed)
                ? completed.ToLocalTime().ToString("dd MMM yy") : "—";
            history.AppendLine($"{date}<pos=25%><b>{entry.Stats.Points:N0}</b><pos=44%>{entry.Stats.Accuracy:P0}" +
                $"<pos=63%>{entry.Stats.HitRate:P0}<pos=81%>+{entry.Credits:N0}");
        }
        profileRight.text = history.Length == 0 ? "No completed runs yet" : history.ToString().TrimEnd();
    }

    private void RefreshProfileRecords()
    {
        for (int i = 0; i < SessionManager.CampaignLevelCount; i++)
        {
            recordNames[i].text = $"{i + 1:00}  {_session.GetLevelName(i)}";
            recordValues[i].text = FormatRecord(_progression.GetLevelRecord(i + 1));
        }
        recordValues[SessionManager.CampaignLevelCount].text = FormatRecord(_progression.GetCampaignRecord());
    }

    private static string FormatRecord(int? score) => score.HasValue ? score.Value.ToString("N0") : "—";

    public void ClaimAchievement(int index)
    {
        if (!profilePanel.activeSelf || _profileTab != Tab.Achievements ||
            !_progression.ClaimAchievement(index)) return;

        targetAudio?.RewardClaimed();
    }

    private static string Colored(string value, Color color) =>
        $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>{value}</color>";
}
