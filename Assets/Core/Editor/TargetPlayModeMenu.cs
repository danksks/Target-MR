using UnityEditor;

internal static class TargetPlayModeMenu
{
    private const string Simulation = "Target/Editor Simulation";
    private const string Headset = "Target/Headset Test";
    private const string MixedReality = "Target/MR Mode";

    [InitializeOnLoadMethod]
    private static void Initialize() => EditorApplication.delayCall += UpdateCheckmarks;

    [MenuItem(Simulation, false, 0)]
    private static void SelectSimulation() => Select(QuickMenuUI.PlayMode.EditorSimulation);

    [MenuItem(Headset, false, 1)]
    private static void SelectHeadset() => Select(QuickMenuUI.PlayMode.HeadsetTest);

    [MenuItem(MixedReality, false, 2)]
    private static void SelectMixedReality() => Select(QuickMenuUI.PlayMode.MRMode);

    [MenuItem(Simulation, true)]
    [MenuItem(Headset, true)]
    [MenuItem(MixedReality, true)]
    private static bool CanSelect() => !EditorApplication.isPlayingOrWillChangePlaymode;

    private static void Select(QuickMenuUI.PlayMode mode)
    {
        if (!CanSelect()) return;

        QuickMenuUI.EditorPlayMode = mode;
        UpdateCheckmarks();
    }

    private static void UpdateCheckmarks()
    {
        var mode = QuickMenuUI.EditorPlayMode;
        Menu.SetChecked(Simulation, mode == QuickMenuUI.PlayMode.EditorSimulation);
        Menu.SetChecked(Headset, mode == QuickMenuUI.PlayMode.HeadsetTest);
        Menu.SetChecked(MixedReality, mode == QuickMenuUI.PlayMode.MRMode);
    }
}
