using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class CollectionUI : MonoBehaviour
{
    [SerializeField] private ProgressionManager _progression;
    [SerializeField] private TargetAudio targetAudio;
    [SerializeField] private GameObject shopPanel;
    [SerializeField] private TMP_Text shopBalance;
    [SerializeField] private TMP_Text shopFeedback;
    [SerializeField] private CollectionRow[] collectionRows;
    [SerializeField] private TMP_Text shopLoadout;
    private const int OptionsPerRow = 3;
    private int _previewModel;
    private int _previewSkin;
    [SerializeField] private Image shopFeedbackSurface;
    [SerializeField] private Color accent = new(0.40f, 0.91f, 0.96f);
    [SerializeField] private Color success = new(0.54f, 0.91f, 0.67f);
    [SerializeField] private Color muted = new(0.70f, 0.76f, 0.80f);
    [SerializeField] private Color error = new(1f, 0.60f, 0.50f);
    private string _achievementNotice;

    [System.Serializable]
    private struct CollectionRow
    {
        public CollectionOption[] options;
        public Button action;
        public TMP_Text actionLabel;
    }

    [System.Serializable]
    private struct CollectionOption
    {
        public Outline outline;
        public Image equippedMarker;
        public TMP_Text label;
        public Image sample;
        public Image trim;
    }

    private void OnEnable()
    {
        _progression.OnBalanceChanged += BalanceChanged;
        _progression.OnCollectionChanged += RefreshShop;
        _progression.OnAchievementUnlocked += AchievementUnlocked;
    }

    private void OnDisable()
    {
        _progression.OnBalanceChanged -= BalanceChanged;
        _progression.OnCollectionChanged -= RefreshShop;
        _progression.OnAchievementUnlocked -= AchievementUnlocked;
        ClearShopFeedback();
    }

    public void Show()
    {
        _previewModel = _progression.SelectedModel;
        _previewSkin = _progression.SelectedSkin;
        ClearShopFeedback();
        RefreshShop();
    }

    private void AchievementUnlocked(string names) => _achievementNotice = names;

    public void PreviewCollectionItem(int option)
    {
        if (!shopPanel.activeSelf || _progression == null || option < 0 ||
            option / OptionsPerRow >= _progression.ModelCount) return;

        int model = option / OptionsPerRow;
        int skin = option % OptionsPerRow;
        if (skin >= _progression.GetModel(model).Skins.Length) return;
        _previewModel = model;
        _previewSkin = skin;
        ClearShopFeedback();
        RefreshShop();
    }

    public void ApplyCollectionItem(int modelIndex)
    {
        if (!shopPanel.activeSelf || _progression == null || modelIndex < 0 ||
            modelIndex >= _progression.ModelCount) return;

        var model = _progression.GetModel(modelIndex);
        int skinIndex = modelIndex == _previewModel ? _previewSkin : 0;
        var skin = model.Skins[skinIndex];
        bool modelOwned = _progression.IsModelUnlocked(modelIndex);
        if ((!modelOwned && skinIndex > 0) || _progression.IsEquipmentApplied(modelIndex, skinIndex)) return;

        _achievementNotice = null;
        string name = skinIndex == 0 ? model.Name : skin.Name;
        int price = skinIndex == 0 ? model.Price : skin.Price;
        ProgressionManager.SkinResult result;
        if (skinIndex > 0 && !_progression.IsSkinUnlocked(modelIndex, skinIndex) && _progression.Credits < price)
        {
            result = ProgressionManager.SkinResult.InsufficientBalance;
        }
        else
        {
            result = _progression.BuyOrEquipModel(modelIndex);
            if (result is ProgressionManager.SkinResult.Equipped or ProgressionManager.SkinResult.Purchased)
            {
                var skinResult = _progression.BuyOrEquipSkin(skinIndex);
                if (skinResult != ProgressionManager.SkinResult.Equipped) result = skinResult;
                _previewModel = modelIndex;
                _previewSkin = skinIndex;
                RefreshShop();
            }
        }

        targetAudio?.CollectionResult(result);
        if (shopFeedback == null) return;
        string message = result switch
        {
            ProgressionManager.SkinResult.Purchased => $"{name} purchased",
            ProgressionManager.SkinResult.Equipped => $"{name} equipped",
            ProgressionManager.SkinResult.InsufficientBalance => $"Not enough credits. Need {price - _progression.Credits} CR more.",
            _ => $"{name} unavailable"
        };
        Color tint = result == ProgressionManager.SkinResult.Purchased ? success :
            result == ProgressionManager.SkinResult.Equipped ? accent : error;
        if (_progression.EquipmentChangePending && result is ProgressionManager.SkinResult.Purchased or ProgressionManager.SkinResult.Equipped)
            message = $"{name} applies when released";
        shopFeedback.text = _achievementNotice == null ? message : $"{message}\n<size=82%>Unlocked · {_achievementNotice}</size>";
        shopFeedback.color = tint;
        if (shopFeedbackSurface != null)
        {
            shopFeedbackSurface.color = Color.Lerp(new Color32(16, 25, 32, 255), tint, 0.13f);
            shopFeedbackSurface.enabled = true;
        }

        CancelInvoke(nameof(ClearShopFeedback));
        Invoke(nameof(ClearShopFeedback), 4f);
    }

    private void ClearShopFeedback()
    {
        CancelInvoke(nameof(ClearShopFeedback));
        if (shopFeedback != null) shopFeedback.text = "";
        if (shopFeedbackSurface != null) shopFeedbackSurface.enabled = false;
    }

    private void BalanceChanged(int balance) => RefreshShop();

    private void ShowBalance(int balance)
    {
        if (shopBalance != null) shopBalance.text = $"Credits  <b>{balance:N0} CR</b>";
    }

    private void RefreshShop()
    {
        if (!shopPanel.activeSelf || _progression.ModelCount == 0) return;
        ShowBalance(_progression.Credits);
        for (int modelIndex = 0; modelIndex < collectionRows.Length && modelIndex < _progression.ModelCount; modelIndex++)
        {
            var row = collectionRows[modelIndex];
            var model = _progression.GetModel(modelIndex);
            var bodyMaterials = model.Body.sharedMaterials;
            Material secondary = bodyMaterials.Length > 1 ? bodyMaterials[1] : null;
            for (int skinIndex = 0; skinIndex < row.options.Length; skinIndex++)
            {
                var option = row.options[skinIndex];
                var skin = model.Skins[skinIndex];
                bool preview = modelIndex == _previewModel && skinIndex == _previewSkin;
                bool equipped = _progression.IsEquipmentApplied(modelIndex, skinIndex);
                option.outline.enabled = preview;
                option.equippedMarker.enabled = equipped;
                if (equipped && shopLoadout != null)
                    shopLoadout.text = $"<b>{model.Name}</b>  ·  {skin.Name}";

                if (skinIndex == 0)
                {
                    option.label.text = model.Name;
                    option.sample.sprite = model.Preview;
                }
                else
                {
                    option.label.text = $"<b>{skin.Name}</b>\n<size=85%>{Colored($"{skin.Price:N0} CR", muted)}</size>";
                    Color body = skin.Material != null ? skin.Material.color : muted;
                    option.sample.color = body;
                    Material trim = skin.Accent != null ? skin.Accent : secondary;
                    option.trim.color = trim != null ? trim.color : body;
                }
            }

            int selectedSkin = modelIndex == _previewModel ? _previewSkin : 0;
            bool modelOwned = _progression.IsModelUnlocked(modelIndex);
            bool locked = selectedSkin > 0 && !modelOwned;
            bool owned = selectedSkin > 0 ? _progression.IsSkinUnlocked(modelIndex, selectedSkin) : modelOwned;
            bool selected = _progression.IsEquipmentApplied(modelIndex, selectedSkin);
            int price = selectedSkin > 0 ? model.Skins[selectedSkin].Price : model.Price;
            string state = locked ? "Locked" : selected ? "Selected" : owned ? "Select" : "Buy";
            row.actionLabel.text = !locked && !owned && selectedSkin == 0
                ? $"{state}  <size=78%>{price:N0} CR</size>" : state;
            row.actionLabel.color = selected ? success : locked ? muted : accent;
            row.action.interactable = !locked && !selected;
        }
    }

    private static string Colored(string value, Color color) =>
        $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>{value}</color>";
}
