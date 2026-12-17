using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

public class ProgressionManager : MonoBehaviour
{
    [Serializable]
    public struct Skin
    {
        public string Name;
        public Material Material;
        public Material Accent;
        [Min(0), Tooltip("Persistent skin identifier. Keep this value when reordering the catalogue.")]
        public int SavedId;
        [Min(0)] public int Price;
    }

    [Serializable]
    public class WeaponModel
    {
        public string Id;
        public string Name;
        [Min(0)] public int Price;
        public Sprite Preview;
        public GameObject Visual;
        public Renderer Body;
        public Renderer Trim;
        public Transform GripAttach;
        public Transform MuzzlePoint;
        public Skin[] Skins;
    }

    // Legacy profiles stored 1 for achievements that had already paid out.
    public enum AchievementState { Locked = 0, Claimed = 1, Unlocked = 2 }

    public enum SkinResult { Unavailable, InsufficientBalance, Equipped, Purchased }
    private enum Achievement
    {
        FirstStep, Sniper, OnFire, Unstoppable, PerfectLevel, QuickReaction,
        PrecisionMaster, Master, Elite, GettingBetter, FirstPurchase, Collector
    }

    private static readonly (string Key, string Name, string Requirement, int Credits)[] Achievements =
    {
        ("Achievement_FirstStep", "First Step", "Confirm level 1", 50),
        ("Achievement_Sharpshooter", "Sniper", "Get 3 center hits in a row", 75),
        ("Achievement_OnFire", "On Fire", "Activate the ×2 combo", 75),
        ("Achievement_Unstoppable", "Unstoppable", "Hit 10 times in a row", 100),
        ("Achievement_PerfectLevel", "Perfect Level", "Score 1,700 on a level", 150),
        ("Achievement_QuickReaction", "Quick Reaction", "Confirm level 8 with no timeouts", 75),
        ("Achievement_PrecisionMaster", "Precision Master", "Finish a run with 90%+ accuracy", 150),
        ("Achievement_Master", "Master", "Finish a run", 200),
        ("Achievement_Elite", "Elite", "Score 15,000+ in a run", 250),
        ("Achievement_GettingBetter", "Getting Better", "Improve an existing level record", 50),
        ("Achievement_FirstPurchase", "First Purchase", "Make a paid purchase", 50),
        ("Achievement_Collector", "Collector", "Purchase five different paid items", 100)
    };

    [Serializable]
    public struct CampaignEntry
    {
        public string CompletedUtc;
        public RunStats Stats;
        public int Credits;
    }

    [Serializable]
    private class ProfileData
    {
        public RunStats Lifetime;
        public int CompletedCampaigns;
        public int PaidPurchases;
        public List<CampaignEntry> History = new();
    }

    private const string ProfileDataKey = "Target.ProfileStats";
    private const int HistoryLimit = 5;
    private ProfileData _profile = new();

    public RunStats LifetimeStats => _profile.Lifetime;
    public int CompletedCampaigns => _profile.CompletedCampaigns;
    public IReadOnlyList<CampaignEntry> CampaignHistory => _profile.History;
    public int UnlockedAchievementCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < AchievementCount; i++)
                if (IsAchievementUnlocked(i)) count++;
            return count;
        }
    }

    public struct RewardBreakdown
    {
        public int ScoreConversion;
        public int FirstClear;
        public int ImprovedLevelRecord;
        public int CampaignCompletion;

        public int Total => ScoreConversion + FirstClear + ImprovedLevelRecord + CampaignCompletion;

        public void Include(RewardBreakdown reward)
        {
            ScoreConversion += reward.ScoreConversion;
            FirstClear += reward.FirstClear;
            ImprovedLevelRecord += reward.ImprovedLevelRecord;
            CampaignCompletion += reward.CampaignCompletion;
        }
    }

    public struct LevelReward
    {
        public RewardBreakdown Credits;
        public int? PreviousLevelRecord;
        public int? PreviousCampaignRecord;

        internal int Unlocks;
        internal int BullseyeStreak;
        internal int HitStreak;
        internal int BestHitStreak;
    }

    private const int CurrentProfileVersion = 1;
    private const string ProfileVersionKey = "Target.ProfileVersion";
    private const string CreditsKey = "Target.Credits";
    private const string CampaignRecordKey = "Target.CampaignRecord";
    private static string LevelRecordKey(int level) => $"Target.LevelRecord.{level}";

    private const int RetiredSandId = 1;
    private const string ClassicSkinSelectionKey = "SelectedSkin";
    private const string SandOwnershipKey = "SkinUnlocked_1";

    public static ProgressionManager Instance { get; private set; }

    [Header("Collection")]
    [SerializeField] private PistolShooter pistol;
    [SerializeField] private WeaponModel[] models;
    private XRGrabInteractable _equipment;
    private int _appliedModel = -1;
    private int _appliedSkin = -1;

    [Header("Credit Rewards")]
    [SerializeField, Min(1)] private int scorePerCredit = 10;
    [SerializeField, Min(0)] private int firstClearCredits = 50;
    [SerializeField, Min(0)] private int improvedRecordCredits = 25;
    [SerializeField, Min(0)] private int campaignCompletionCredits = 200;
    [SerializeField, Min(0)] private int firstStepCredits = 50;
    [SerializeField, Min(0)] private int sniperCredits = 75;
    [SerializeField, Min(0)] private int masterCredits = 200;

    public event Action<int> OnBalanceChanged;
    public event Action OnCollectionChanged;
    public event Action<string> OnAchievementUnlocked;
    public event Action OnProgressReset;

    public int Credits { get; private set; }
    public int SelectedModel { get; private set; }
    public int SelectedSkin { get; private set; }
    public int ModelCount => models?.Length ?? 0;
    public int SkinCount => ModelCount == 0 ? 0 : models[SelectedModel].Skins.Length;
    public bool EquipmentChangePending => SelectedModel != _appliedModel || SelectedSkin != _appliedSkin;
    public int AchievementCount => Achievements.Length;
    private int _bullseyeStreak;
    private int _hitStreak;

    private void Awake()
    {
        Instance = this;
        if (pistol != null)
        {
            _equipment = pistol.GetComponent<XRGrabInteractable>();
            if (_equipment != null) _equipment.selectExited.AddListener(ApplyAfterRelease);
        }
        LoadProfile();
    }

    private void LoadProfile()
    {
        if (PlayerPrefs.GetInt(ProfileVersionKey, 0) < CurrentProfileVersion)
        {
            ClearGameProgress();
            PlayerPrefs.SetInt(ProfileVersionKey, CurrentProfileVersion);
            PlayerPrefs.Save();
        }

        if (PlayerPrefs.HasKey(ProfileDataKey))
            _profile = JsonUtility.FromJson<ProfileData>(PlayerPrefs.GetString(ProfileDataKey)) ?? new ProfileData();

        int ownedPaidItems = PlayerPrefs.GetInt(SandOwnershipKey, 0) == 1 ? 1 : 0;
        for (int model = 0; model < ModelCount; model++)
        {
            if (model > 0 && models[model].Price > 0 && IsModelUnlocked(model)) ownedPaidItems++;
            for (int skin = 1; skin < models[model].Skins.Length; skin++)
                if (models[model].Skins[skin].Price > 0 && IsSkinUnlocked(model, skin)) ownedPaidItems++;
        }
        _profile.PaidPurchases = Mathf.Max(_profile.PaidPurchases, ownedPaidItems);
        if (PlayerPrefs.GetInt(ClassicSkinSelectionKey, 0) == RetiredSandId)
        {
            PlayerPrefs.SetInt(ClassicSkinSelectionKey, 0);
            PlayerPrefs.Save();
        }

        Credits = PlayerPrefs.GetInt(CreditsKey, 0);
        ResetStreak();
        int selected = PlayerPrefs.GetInt("Target.SelectedModel", 0);
        SelectedModel = IsModelUnlocked(selected) ? selected : 0;
        RestoreSelectedSkin();
        ApplyEquipment();
    }

    private void OnDestroy()
    {
        if (_equipment != null) _equipment.selectExited.RemoveListener(ApplyAfterRelease);
        if (Instance == this) Instance = null;
    }

    private static string ModelKey(WeaponModel model) => $"Target.Model.{model.Id}";
    private string SelectedSkinKey(int model) => model == 0 ? ClassicSkinSelectionKey : $"{ModelKey(models[model])}.SelectedSkin";
    private string SkinKey(int model, int skin)
    {
        int savedId = models[model].Skins[skin].SavedId;
        return model == 0 ? $"SkinUnlocked_{savedId}" : $"{ModelKey(models[model])}.Skin.{savedId}";
    }

    public WeaponModel GetModel(int index) => models[index];
    public Skin GetSkin(int index) => models[SelectedModel].Skins[index];

    public bool IsModelUnlocked(int index) => index >= 0 && index < ModelCount &&
        (index == 0 || PlayerPrefs.GetInt(ModelKey(models[index]), 0) == 1);

    public bool IsSkinUnlocked(int index) => IsSkinUnlocked(SelectedModel, index);

    public bool IsSkinUnlocked(int model, int skin) => skin >= 0 && skin < models[model].Skins.Length &&
        (skin == 0 || PlayerPrefs.GetInt(SkinKey(model, skin), 0) == 1);

    public SkinResult BuyOrEquipModel(int index)
    {
        if (index < 0 || index >= ModelCount || models[index].Visual == null || _equipment == null)
            return SkinResult.Unavailable;
        if (index == SelectedModel) return SkinResult.Equipped;

        bool owned = IsModelUnlocked(index);
        var result = Acquire(owned, models[index].Price, ModelKey(models[index]), out int unlocks);
        if (result == SkinResult.InsufficientBalance) return result;

        SelectedModel = index;
        PlayerPrefs.SetInt("Target.SelectedModel", index);
        RestoreSelectedSkin();
        SaveCollection(result, unlocks);
        return result;
    }

    public SkinResult BuyOrEquipSkin(int index)
    {
        if (index < 0 || index >= SkinCount || GetSkin(index).Material == null || _equipment == null)
            return SkinResult.Unavailable;
        if (index == SelectedSkin) return SkinResult.Equipped;

        bool owned = IsSkinUnlocked(index);
        var result = Acquire(owned, GetSkin(index).Price, SkinKey(SelectedModel, index), out int unlocks);
        if (result == SkinResult.InsufficientBalance) return result;

        SelectedSkin = index;
        PlayerPrefs.SetInt(SelectedSkinKey(SelectedModel), GetSkin(index).SavedId);
        SaveCollection(result, unlocks);
        return result;
    }

    private SkinResult Acquire(bool owned, int price, string key, out int unlocks)
    {
        unlocks = 0;
        if (owned) return SkinResult.Equipped;
        price = Mathf.Max(0, price);
        if (Credits < price) return SkinResult.InsufficientBalance;

        Credits -= price;
        PlayerPrefs.SetInt(key, 1);
        if (price > 0)
        {
            _profile.PaidPurchases++;
            unlocks = Eligible(Achievement.FirstPurchase, true) |
                Eligible(Achievement.Collector, _profile.PaidPurchases >= 5);
            SaveAchievements(unlocks);
            SaveProfile();
        }
        PlayerPrefs.SetInt(CreditsKey, Credits);
        return SkinResult.Purchased;
    }

    private void SaveCollection(SkinResult result, int unlocks)
    {
        ApplyEquipment();
        PlayerPrefs.Save();
        if (result == SkinResult.Purchased) OnBalanceChanged?.Invoke(Credits);
        OnCollectionChanged?.Invoke();
        NotifyAchievements(unlocks);
    }

    private void RestoreSelectedSkin()
    {
        SelectedSkin = 0;
        if (ModelCount == 0) return;

        int savedId = PlayerPrefs.GetInt(SelectedSkinKey(SelectedModel), 0);
        int selected = Array.FindIndex(models[SelectedModel].Skins, skin => skin.SavedId == savedId);
        if (IsSkinUnlocked(selected) && GetSkin(selected).Material != null)
            SelectedSkin = selected;
    }

    public bool IsEquipmentApplied(int model, int skin) => _appliedModel == model && _appliedSkin == skin;

    private void ApplyAfterRelease(SelectExitEventArgs _)
    {
        if (!EquipmentChangePending) return;
        ApplyEquipment();
        if (!EquipmentChangePending) OnCollectionChanged?.Invoke();
    }

    private void ApplyEquipment()
    {
        if (pistol == null || _equipment == null || _equipment.isSelected || ModelCount == 0 || !EquipmentChangePending) return;

        var model = models[SelectedModel];
        var skin = GetSkin(SelectedSkin);
        for (int index = 0; index < ModelCount; index++)
            models[index].Visual.SetActive(index == SelectedModel);

        model.Body.sharedMaterial = skin.Material;
        if (model.Trim != null && skin.Accent != null) model.Trim.sharedMaterial = skin.Accent;
        _equipment.attachTransform = model.GripAttach;
        pistol.SetMuzzlePoint(model.MuzzlePoint);
        _appliedModel = SelectedModel;
        _appliedSkin = SelectedSkin;
    }

    public int? GetLevelRecord(int level) => ReadRecord(LevelRecordKey(level));
    public int? GetCampaignRecord() => ReadRecord(CampaignRecordKey);

    private static int? ReadRecord(string key) =>
        PlayerPrefs.HasKey(key) ? PlayerPrefs.GetInt(key) : null;

    public LevelReward PreviewLevelReward(int level, RunStats stats, IReadOnlyList<int> baseScores, RunStats? campaign)
    {
        int? previous = GetLevelRecord(level);
        bool improved = previous.HasValue && stats.Points > previous.Value;
        int bullseyes = _bullseyeStreak;
        int hits = _hitStreak;
        int bestHits = hits;
        int precision = 0;
        int unlocks = 0;
        foreach (int baseScore in baseScores)
        {
            bullseyes = baseScore == 100 ? bullseyes + 1 : 0;
            hits = baseScore > 0 ? hits + 1 : 0;
            precision = baseScore >= 75 ? precision + 1 : 0;
            bestHits = Mathf.Max(bestHits, hits);
            unlocks |= Eligible(Achievement.Sniper, bullseyes == 3);
            unlocks |= Eligible(Achievement.OnFire, precision == 5);
        }

        unlocks |= Eligible(Achievement.FirstStep, level == 1) |
            Eligible(Achievement.Unstoppable, bestHits >= 10) |
            Eligible(Achievement.PerfectLevel, stats.Points >= SessionManager.MaxLevelScore) |
            Eligible(Achievement.QuickReaction, level == 8 && stats.Timeouts == 0) |
            Eligible(Achievement.GettingBetter, improved);
        if (campaign is RunStats final)
        {
            unlocks |= Eligible(Achievement.Master, true) |
                Eligible(Achievement.PrecisionMaster, final.Attempts > 0 && final.BasePoints >= final.Attempts * 90) |
                Eligible(Achievement.Elite, final.Points >= 15000);
        }

        return new LevelReward
        {
            PreviousLevelRecord = previous,
            PreviousCampaignRecord = campaign.HasValue ? GetCampaignRecord() : null,
            Unlocks = unlocks,
            BullseyeStreak = bullseyes,
            HitStreak = hits,
            BestHitStreak = bestHits,
            Credits = new RewardBreakdown
            {
                ScoreConversion = Mathf.Max(0, stats.Points) / Mathf.Max(1, scorePerCredit),
                FirstClear = !previous.HasValue ? firstClearCredits : 0,
                ImprovedLevelRecord = improved ? improvedRecordCredits : 0,
                CampaignCompletion = campaign.HasValue ? campaignCompletionCredits : 0
            }
        };
    }

    public LevelReward CompleteLevel(int level, RunStats stats, IReadOnlyList<int> baseScores, RunStats? campaign, int priorCampaignCredits)
    {
        LevelReward reward = PreviewLevelReward(level, stats, baseScores, campaign);
        if (!reward.PreviousLevelRecord.HasValue || stats.Points > reward.PreviousLevelRecord.Value)
            PlayerPrefs.SetInt(LevelRecordKey(level), stats.Points);

        _bullseyeStreak = reward.BullseyeStreak;
        _hitStreak = reward.HitStreak;
        _profile.Lifetime.Include(stats);
        _profile.Lifetime.BestStreak = Mathf.Max(_profile.Lifetime.BestStreak, reward.BestHitStreak);

        if (campaign is RunStats final)
        {
            if (!reward.PreviousCampaignRecord.HasValue || final.Points > reward.PreviousCampaignRecord.Value)
                PlayerPrefs.SetInt(CampaignRecordKey, final.Points);

            _profile.CompletedCampaigns++;
            _profile.History.Insert(0, new CampaignEntry
            {
                CompletedUtc = DateTime.UtcNow.ToString("O"),
                Stats = final,
                Credits = priorCampaignCredits + reward.Credits.Total
            });
            if (_profile.History.Count > HistoryLimit)
                _profile.History.RemoveAt(HistoryLimit);
        }

        SaveAchievements(reward.Unlocks);
        Credits += reward.Credits.Total;
        PlayerPrefs.SetInt(CreditsKey, Credits);
        SaveProfile();
        PlayerPrefs.Save();

        if (reward.Credits.Total > 0) OnBalanceChanged?.Invoke(Credits);
        NotifyAchievements(reward.Unlocks);
        return reward;
    }

    private void SaveProfile() => PlayerPrefs.SetString(ProfileDataKey, JsonUtility.ToJson(_profile));

    public void ResetStreak()
    {
        _bullseyeStreak = 0;
        _hitStreak = 0;
    }

    public bool ResetProgress()
    {
        if (SessionManager.Instance != null && SessionManager.Instance.IsRunning) return false;

        ClearGameProgress();
        Credits = 0;
        SelectedModel = 0;
        SelectedSkin = 0;
        ResetStreak();
        ApplyEquipment();
        PlayerPrefs.Save();
        OnBalanceChanged?.Invoke(Credits);
        OnCollectionChanged?.Invoke();
        OnProgressReset?.Invoke();
        return true;
    }

    private void ClearGameProgress()
    {
        _profile = new ProfileData();
        PlayerPrefs.DeleteKey(ProfileDataKey);
        PlayerPrefs.DeleteKey("TotalScore");
        PlayerPrefs.DeleteKey(CreditsKey);
        PlayerPrefs.DeleteKey(CampaignRecordKey);
        for (int level = 1; level <= SessionManager.CampaignLevelCount; level++)
            PlayerPrefs.DeleteKey(LevelRecordKey(level));
        PlayerPrefs.DeleteKey("Target.SelectedModel");
        PlayerPrefs.DeleteKey(SandOwnershipKey);
        for (int model = 0; model < ModelCount; model++)
        {
            PlayerPrefs.DeleteKey(ModelKey(models[model]));
            PlayerPrefs.DeleteKey(SelectedSkinKey(model));
            for (int skin = 0; skin < models[model].Skins.Length; skin++)
                PlayerPrefs.DeleteKey(SkinKey(model, skin));
        }
        foreach (var achievement in Achievements)
            PlayerPrefs.DeleteKey(achievement.Key);
    }

    public string GetAchievementName(int index) => Achievements[index].Name;
    public string GetAchievementRequirement(int index) => Achievements[index].Requirement;
    public AchievementState GetAchievementState(int index) =>
        (AchievementState)PlayerPrefs.GetInt(Achievements[index].Key, 0);

    public bool IsAchievementUnlocked(int index) => GetAchievementState(index) != AchievementState.Locked;

    public int PendingAchievementCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < AchievementCount; i++)
                if (GetAchievementState(i) == AchievementState.Unlocked) count++;
            return count;
        }
    }

    public string GetLockedAchievementProgress(int index) => (Achievement)index switch
    {
        Achievement.Sniper => $"{_bullseyeStreak}/3",
        Achievement.Unstoppable => $"{LifetimeStats.BestStreak}/10",
        Achievement.Elite => $"{GetCampaignRecord() ?? 0:N0}/15,000",
        Achievement.Collector => $"{_profile.PaidPurchases}/5",
        _ => "0/1"
    };

    public bool ClaimAchievement(int index)
    {
        if (index < 0 || index >= AchievementCount || GetAchievementState(index) != AchievementState.Unlocked)
            return false;

        PlayerPrefs.SetInt(Achievements[index].Key, (int)AchievementState.Claimed);
        Credits += GetAchievementCredits(index);
        PlayerPrefs.SetInt(CreditsKey, Credits);
        PlayerPrefs.Save();
        OnBalanceChanged?.Invoke(Credits);
        return true;
    }

    public int GetAchievementCredits(int index) => (Achievement)index switch
    {
        Achievement.FirstStep => firstStepCredits,
        Achievement.Sniper => sniperCredits,
        Achievement.Master => masterCredits,
        _ => Achievements[index].Credits
    };

    private int Eligible(Achievement achievement, bool met) =>
        met && !IsAchievementUnlocked((int)achievement) ? 1 << (int)achievement : 0;

    private void SaveAchievements(int unlocks)
    {
        for (int i = 0; i < AchievementCount; i++)
            if ((unlocks & (1 << i)) != 0)
                PlayerPrefs.SetInt(Achievements[i].Key, (int)AchievementState.Unlocked);
    }

    private void NotifyAchievements(int unlocks)
    {
        if (unlocks == 0) return;
        var names = new List<string>();
        for (int i = 0; i < AchievementCount; i++)
            if ((unlocks & (1 << i)) != 0) names.Add(Achievements[i].Name);
        OnAchievementUnlocked?.Invoke(string.Join(" · ", names));
    }
}
