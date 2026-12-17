using UnityEngine;
using UnityEngine.UI;

public class TargetAudio : MonoBehaviour
{
    private static readonly string[] VolumeKeys = { "Target.Volume", "Target.MusicVolume", "Target.EffectsVolume" };

    [SerializeField] private SessionManager session;
    [SerializeField] private ProgressionManager progression;
    [SerializeField] private Transform menu;
    [SerializeField] private AudioSource music;
    [SerializeField] private AudioSource effects;
    [SerializeField] private AudioSource shotSource;

    [Header("Gameplay")]
    [SerializeField] private AudioClip hit25;
    [SerializeField] private AudioClip hit50;
    [SerializeField] private AudioClip hit75;
    [SerializeField] private AudioClip hit100;
    [SerializeField] private AudioClip miss;
    [SerializeField] private AudioClip comboUp;
    [SerializeField] private AudioClip levelComplete;
    [SerializeField] private AudioClip campaignComplete;

    [Header("Interface")]
    [SerializeField] private AudioClip click;
    [SerializeField] private AudioClip purchased;
    [SerializeField] private AudioClip achievement;
    [SerializeField] private AudioClip denied;

    private readonly float[] _volume = { 1f, .55f, .8f };
    private float _musicGain;
    private float _effectsGain;
    private float _shotGain;
    private Button[] _buttons;
    private AudioClip _queuedUi;
    private int _queuedPriority;

    private void Awake()
    {
        _musicGain = music.volume;
        _effectsGain = effects.volume;
        _shotGain = shotSource.volume;
        for (int i = 0; i < _volume.Length; i++)
            _volume[i] = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKeys[i], _volume[i]));
        ApplyVolumes();
    }

    private void OnEnable()
    {
        session.OnShotResolved += ShotResolved;
        session.OnLevelCompleted += LevelCompleted;
        session.OnSessionFinished += CampaignCompleted;
        progression.OnAchievementUnlocked += AchievementUnlocked;

        _buttons = menu.GetComponentsInChildren<Button>(true);
        foreach (var button in _buttons)
            button.onClick.AddListener(ButtonClicked);
        if (!music.isPlaying) music.Play();
    }

    private void OnDisable()
    {
        session.OnShotResolved -= ShotResolved;
        session.OnLevelCompleted -= LevelCompleted;
        session.OnSessionFinished -= CampaignCompleted;
        progression.OnAchievementUnlocked -= AchievementUnlocked;
        foreach (var button in _buttons)
            if (button != null) button.onClick.RemoveListener(ButtonClicked);
        FlushVolumes();
        CancelInvoke();
        _queuedUi = null;
        _queuedPriority = 0;
        music.Stop();
        effects.Stop();
    }

    public float GetVolume(int channel) => _volume[channel];

    public void SetVolume(int channel, float value)
    {
        _volume[channel] = Mathf.Clamp01(value);
        ApplyVolumes();
        PlayerPrefs.SetFloat(VolumeKeys[channel], _volume[channel]);
        CancelInvoke(nameof(SaveVolumes));
        Invoke(nameof(SaveVolumes), .2f);
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused) FlushVolumes();
    }

    private void FlushVolumes()
    {
        if (!IsInvoking(nameof(SaveVolumes))) return;
        CancelInvoke(nameof(SaveVolumes));
        SaveVolumes();
    }

    private void SaveVolumes() => PlayerPrefs.Save();

    private void ApplyVolumes()
    {
        AudioListener.volume = _volume[0];
        music.volume = _musicGain * _volume[1];
        effects.volume = _effectsGain * _volume[2];
        shotSource.volume = _shotGain * _volume[2];
    }

    private void ShotResolved(int points, bool comboIncreased)
    {
        Play(points switch
        {
            25 => hit25, 50 => hit50, 75 => hit75, 100 => hit100,
            _ => miss
        });
        if (comboIncreased) Invoke(nameof(PlayCombo), .13f);
    }

    private void PlayCombo() => Play(comboUp, .63f);
    private void LevelCompleted() => QueueUi(levelComplete, 4);
    private void CampaignCompleted(RunStats _, ProgressionManager.RewardBreakdown __, int? ___) =>
        QueueUi(campaignComplete, 5);
    private void ButtonClicked() => QueueUi(click, 1);
    private void AchievementUnlocked(string _)
    {
        CancelInvoke(nameof(PlayAchievement));
        Invoke(nameof(PlayAchievement), .84f);
    }

    private void PlayAchievement() => Play(achievement, .76f);

    public void RewardClaimed() => QueueUi(purchased, 2);

    public void CollectionResult(ProgressionManager.SkinResult result)
    {
        if (result == ProgressionManager.SkinResult.Purchased)
            QueueUi(purchased, 2);
        else if (result is ProgressionManager.SkinResult.InsufficientBalance or ProgressionManager.SkinResult.Unavailable)
            QueueUi(denied, 2);
    }

    private void QueueUi(AudioClip clip, int priority)
    {
        // Use the most relevant cue when a click also changes the game in the same frame.
        if (clip == null || priority < _queuedPriority) return;
        _queuedUi = clip;
        _queuedPriority = priority;
    }

    private void LateUpdate()
    {
        if (_queuedUi == null) return;
        Play(_queuedUi, _queuedUi == click ? .28f : .76f);
        _queuedUi = null;
        _queuedPriority = 0;
    }

    private void Play(AudioClip clip, float gain = 1f)
    {
        if (clip != null) effects.PlayOneShot(clip, gain);
    }
}
