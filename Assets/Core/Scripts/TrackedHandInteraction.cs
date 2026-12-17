using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

[DefaultExecutionOrder(XRInteractionUpdateOrder.k_UIInputModule - 1)]
public class TrackedHandInteraction : MonoBehaviour
{
    [SerializeField] private XRHandTrackingEvents handTracking;
    [SerializeField] private NearFarInteractor pinch;
    [SerializeField] private XRPokeInteractor poke;
    [SerializeField] private GameObject pinchVisual;

    private const InputTrackingState FullPose = InputTrackingState.Position | InputTrackingState.Rotation;
    private bool _canStartPinch;

    public bool CanUseTrackedHand { get; private set; }
    public bool IsPointingAtUI => pinch.isActiveAndEnabled && pinch.TryGetCurrentUIRaycastResult(out _);

    private void OnEnable()
    {
        DisableInteraction();
        handTracking.trackingLost.AddListener(DisableInteraction);
    }

    private void OnDisable()
    {
        handTracking.trackingLost.RemoveListener(DisableInteraction);
        DisableInteraction();
    }

    private void Update()
    {
        if (!handTracking.handIsTracked)
        {
            DisableInteraction();
            return;
        }

        bool left = handTracking.handedness == Handedness.Left;
        var aim = left ? MetaAimHand.left : MetaAimHand.right;
        var hand = left ? XRHandDevice.leftHand : XRHandDevice.rightHand;
        var flags = aim != null ? (MetaAimFlags)aim.aimFlags.ReadValue() : MetaAimFlags.None;
        if ((flags & (MetaAimFlags.SystemGesture | MetaAimFlags.MenuPressed)) != 0)
        {
            DisableInteraction();
            return;
        }

        CanUseTrackedHand = true;
        bool aimTracked = aim != null && aim.isTracked.isPressed && (flags & MetaAimFlags.Valid) != 0 &&
            HasPose(aim.trackingState.ReadValue());
        bool pinching = aimTracked && aim.indexPressed.isPressed;
        // A held pinch must be released before interaction is restored after tracking loss.
        _canStartPinch = aimTracked && (_canStartPinch || !pinching);
        pinch.enableNearCasting = hand != null && HasPose(hand.pinchTrackingState.ReadValue());
        SetPinchEnabled(_canStartPinch);

        // XRInteractionGroup prioritizes Poke. A pinch or grab takes priority over a new poke.
        poke.enabled = !pinching && !pinch.hasSelection && hand != null &&
            hand.isTracked.isPressed && HasPose(hand.pokeTrackingState.ReadValue());
    }

    private static bool HasPose(int trackingState) =>
        ((InputTrackingState)trackingState & FullPose) == FullPose;

    private void DisableInteraction()
    {
        CanUseTrackedHand = false;
        _canStartPinch = false;
        SetPinchEnabled(false);
        poke.enabled = false;
    }

    private void SetPinchEnabled(bool value)
    {
        pinch.enabled = value;
        if (pinchVisual.activeSelf != value) pinchVisual.SetActive(value);
    }
}
