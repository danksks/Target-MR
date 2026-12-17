using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.Gestures;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;

[DefaultExecutionOrder(XRInteractionUpdateOrder.k_Interactors + 1)]
public class HandPistolInteractor : XRBaseInteractor
{
    [Header("Hand and equipment")]
    [SerializeField] private XRHandTrackingEvents handTracking;
    [SerializeField] private TrackedHandInteraction handUI;
    [SerializeField] private Transform trackingSpace;
    [SerializeField] private PistolShooter pistol;
    [SerializeField] private Transform dock;
    [SerializeField] private XRGrabInteractable terminal;
    [SerializeField] private XRUIInputModule uiInput;

    [Header("Gestures")]
    [SerializeField] private XRHandShape grabAndReadyShape;
    [SerializeField] private XRHandShape shootShape;
    [SerializeField] private XRHandShape releaseShape;
    [SerializeField, Min(0f)] private float grabHoldTime = 0.12f;
    [SerializeField, Min(0f)] private float readyHoldTime = 0.05f;
    [SerializeField, Min(0f)] private float shootHoldTime = 0.04f;
    [SerializeField, Min(0f)] private float releaseHoldTime = 0.10f;
    [SerializeField, Min(0.01f)] private float grabDistance = 0.18f;

    private enum Shape { Neutral, Ready, Shoot, Release }

    private const float DockTolerance = 0.05f;
    private const float PoseTimeout = 0.20f;
    private readonly List<IUIInteractor> _uiInteractors = new();
    private XRGrabInteractable _equipment;
    private Shape _shape;
    private float _shapeSince;
    private float _poseTime = float.NegativeInfinity;
    private bool _canGrab;
    private bool _shotArmed;

    public override bool isSelectActive => base.isSelectActive && hasSelection;

    public override bool CanSelect(IXRSelectInteractable interactable) =>
        ReferenceEquals(interactable, _equipment) && base.CanSelect(interactable);

    protected override void Awake()
    {
        base.Awake();
        _equipment = pistol.GetComponent<XRGrabInteractable>();
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        handTracking.jointsUpdated.AddListener(OnJointsUpdated);
        handTracking.trackingLost.AddListener(CancelTracking);
    }

    protected override void OnDisable()
    {
        handTracking.jointsUpdated.RemoveListener(OnJointsUpdated);
        handTracking.trackingLost.RemoveListener(CancelTracking);
        ClearTracking();
        base.OnDisable();
    }

    protected override void OnSelectExited(SelectExitEventArgs args)
    {
        _canGrab = false;
        _shotArmed = false;
        base.OnSelectExited(args);
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused) CancelTracking();
    }

    private void OnJointsUpdated(XRHandJointsUpdatedEventArgs args)
    {
        var hand = args.hand;
        if (!hand.isTracked || !hand.GetJoint(XRHandJointID.Palm).TryGetPose(out var palm) ||
            !hand.GetJoint(XRHandJointID.IndexMetacarpal).TryGetPose(out var index) ||
            !hand.GetJoint(XRHandJointID.LittleMetacarpal).TryGetPose(out var little))
        {
            _poseTime = float.NegativeInfinity;
            return;
        }

        // Align the grip along the palm, with the index side of the palm upright for either hand.
        Vector3 forward = palm.rotation * Vector3.forward;
        Vector3 up = Vector3.ProjectOnPlane(index.position - little.position, forward);
        if (up.sqrMagnitude < 0.00001f)
        {
            _poseTime = float.NegativeInfinity;
            return;
        }

        transform.SetPositionAndRotation(trackingSpace.TransformPoint(palm.position),
            trackingSpace.rotation * Quaternion.LookRotation(forward, up));
        _poseTime = Time.unscaledTime;

        Shape shape = releaseShape.CheckConditions(args) ? Shape.Release :
            grabAndReadyShape.CheckConditions(args) ? Shape.Ready :
            shootShape.CheckConditions(args) ? Shape.Shoot : Shape.Neutral;
        if (shape == _shape) return;
        _shape = shape;
        _shapeSince = _poseTime;
    }

    private void Update()
    {
        if (!handUI.CanUseTrackedHand || Time.unscaledTime - _poseTime > PoseTimeout)
        {
            CancelTracking();
            return;
        }

        if (!IsSelecting(_equipment))
        {
            if (_shape != Shape.Ready && _poseTime - _shapeSince >= readyHoldTime)
                _canGrab = true;

            if (_canGrab && HadShape(Shape.Ready, grabHoldTime) && CanGrabAtDock() && !IsUsingInterface())
            {
                interactionManager.SelectEnter((IXRSelectInteractor)this, _equipment);
                _shotArmed = IsSelecting(_equipment) && SessionManager.Instance != null && SessionManager.Instance.CanShoot();
            }
            return;
        }

        if (HadShape(Shape.Release, releaseHoldTime))
        {
            interactionManager.SelectExit((IXRSelectInteractor)this, _equipment);
            return;
        }

        if (SessionManager.Instance == null || !SessionManager.Instance.CanShoot() || IsUsingInterface())
        {
            _shotArmed = false;
            return;
        }

        if (HadShape(Shape.Ready, readyHoldTime))
            _shotArmed = true;

        if (_shotArmed && HadShape(Shape.Shoot, shootHoldTime))
        {
            _shotArmed = false;
            pistol.TryShootFromHand(this);
        }
    }

    private bool HadShape(Shape shape, float holdTime) =>
        _shape == shape && _poseTime - _shapeSince >= holdTime;

    private bool CanGrabAtDock() =>
        interactionManager != null && _equipment.isActiveAndEnabled && !_equipment.isSelected &&
        (_equipment.transform.position - dock.position).sqrMagnitude <= DockTolerance * DockTolerance &&
        (attachTransform.position - _equipment.attachTransform.position).sqrMagnitude <= grabDistance * grabDistance &&
        interactionManager.IsSelectPossible(this, _equipment);

    private bool IsUsingInterface()
    {
        if (terminal.isSelected || handUI.IsPointingAtUI) return true;

        uiInput.GetRegisteredInteractors(_uiInteractors);
        foreach (var interactor in _uiInteractors)
            if (uiInput.GetTrackedDeviceModel(interactor, out var model) && model.select && model.currentRaycast.isValid)
                return true;

        return false;
    }

    private void CancelTracking()
    {
        ClearTracking();
        if (IsSelecting(_equipment)) interactionManager?.SelectCancel((IXRSelectInteractor)this, _equipment);
    }

    private void ClearTracking()
    {
        _poseTime = float.NegativeInfinity;
        _shape = Shape.Neutral;
        _shapeSince = Time.unscaledTime;
        _canGrab = false;
        _shotArmed = false;
    }
}
