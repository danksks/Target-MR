using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class SettingsUI : MonoBehaviour
{
    private const string PointerKey = "Target.PointerEnabled";
    [SerializeField] private TargetAudio targetAudio;
    [SerializeField] private PistolShooter pistol;
    [SerializeField] private TMP_Text pointerStatus;
    [SerializeField] private GameObject generalPanel;
    [SerializeField] private GameObject audioPanel;
    [SerializeField] private Button generalTab;
    [SerializeField] private Button audioTab;
    [SerializeField] private Slider[] volumeSliders;
    [SerializeField] private TMP_Text[] volumeValues;

    public void Initialize()
    {
        pistol.PointerEnabled = PlayerPrefs.GetInt(PointerKey, 1) != 0;
        SelectTab(0);
    }

    public void SelectTab(int index)
    {
        bool audio = index == 1;
        generalPanel.SetActive(!audio);
        audioPanel.SetActive(audio);
        generalTab.interactable = audio;
        audioTab.interactable = !audio;
        Refresh();
    }

    public void Refresh()
    {
        pointerStatus.text = pistol.PointerEnabled ? "Pointer  On" : "Pointer  Off";
        for (int i = 0; i < volumeSliders.Length; i++)
        {
            float volume = targetAudio.GetVolume(i);
            volumeSliders[i].SetValueWithoutNotify(Mathf.RoundToInt(volume * 100f));
            volumeValues[i].text = volume.ToString("P0");
        }
    }

    public void SetMaster(float value) => SetVolume(0, value);
    public void SetMusic(float value) => SetVolume(1, value);
    public void SetSfx(float value) => SetVolume(2, value);

    private void SetVolume(int channel, float value)
    {
        targetAudio.SetVolume(channel, value / 100f);
        volumeValues[channel].text = (value / 100f).ToString("P0");
    }

    public void TogglePointer()
    {
        pistol.PointerEnabled = !pistol.PointerEnabled;
        PlayerPrefs.SetInt(PointerKey, pistol.PointerEnabled ? 1 : 0);
        PlayerPrefs.Save();
        Refresh();
    }
}
