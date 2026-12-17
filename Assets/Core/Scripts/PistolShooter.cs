using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

public class PistolShooter : MonoBehaviour
{
    [Header("Raycast Settings")]
    [SerializeField] private Transform muzzlePoint;
    [SerializeField] private float maxDistance = 50f;
    [SerializeField] private LayerMask hitLayers = ~0;
    [SerializeField] private LayerMask wallLayers = ~0;

    [Header("Visuals & Audio")]
    [SerializeField] private LineRenderer tracerRenderer;
    [SerializeField] private AudioSource shootAudio;
    [SerializeField] private float defaultLaserWidth = 0.003f;
    [SerializeField] private float shotFlashWidth = 0.012f;
    [SerializeField] private float tracerDuration = 0.05f;

    public bool PointerEnabled { get; set; } = true;
    public bool IsHeld => _grabInteractable != null && _grabInteractable.isSelected;
    public bool IsHeldWithHands => IsHeld && _grabInteractable.firstInteractorSelecting is HandPistolInteractor;

    public void SetMuzzlePoint(Transform point) => muzzlePoint = point;

    private XRGrabInteractable _grabInteractable;
    private float _flashTimer;
    private int _lastActivationFrame = -1;
    private LineRenderer _muzzleFlash;

    private void Awake() => _grabInteractable = GetComponent<XRGrabInteractable>();

    private void OnEnable() => _grabInteractable.activated.AddListener(OnShoot);

    private void OnDisable()
    {
        _grabInteractable.activated.RemoveListener(OnShoot);
        if (tracerRenderer != null) tracerRenderer.enabled = false;
        if (_muzzleFlash != null) _muzzleFlash.enabled = false;
        _flashTimer = 0f;
        _lastActivationFrame = -1;
    }

    private void LateUpdate()
    {
        _flashTimer = Mathf.Max(0f, _flashTimer - Time.deltaTime);
        UpdateMuzzleFlash();
        if (tracerRenderer == null) return;

        tracerRenderer.enabled = PointerEnabled && _grabInteractable.isSelected && muzzlePoint != null;
        if (!tracerRenderer.enabled) return;

        UpdatePointer();
    }

    private void UpdatePointer()
    {

        Vector3 start = muzzlePoint.position;
        Vector3 end = start + muzzlePoint.forward * maxDistance;
        int layers = HasPlayArea() ? hitLayers : wallLayers;
        if (Physics.Raycast(start, muzzlePoint.forward, out var hit, maxDistance, layers, QueryTriggerInteraction.Ignore))
            end = hit.point;

        tracerRenderer.SetPosition(0, start);
        tracerRenderer.SetPosition(1, end);
        float width = _flashTimer > 0f ? shotFlashWidth : defaultLaserWidth;
        tracerRenderer.startWidth = width;
        tracerRenderer.endWidth = width;
    }

    private void OnShoot(ActivateEventArgs args)
    {
        // XRI can still report the last UI raycast after a grab has blocked UI input.
        if (args.interactorObject is not IXRSelectInteractor selecting ||
            !_grabInteractable.interactorsSelecting.Contains(selecting) ||
            (args.interactorObject is NearFarInteractor nearFar && !nearFar.blockUIOnInteractableSelection &&
             nearFar.TryGetCurrentUIRaycastResult(out _)) ||
            (args.interactorObject is XRRayInteractor ray && !ray.blockUIOnInteractableSelection &&
             ray.TryGetCurrentUIRaycastResult(out _)))
            return;

        if (!TryShoot()) return;
        if (args.interactorObject is XRBaseInputInteractor interactor)
            interactor.SendHapticImpulse(0.5f, 0.08f);
    }

    public void Shoot() => TryShoot();

    public bool TryShootFromHand(HandPistolInteractor hand)
    {
#if UNITY_EDITOR
        bool editorRange = SessionManager.Instance != null && SessionManager.Instance.IsEditorSimulation;
#else
        const bool editorRange = false;
#endif
        bool ready = editorRange || (WallSelector.Instance != null && WallSelector.Instance.IsReady);
        return ready && _grabInteractable.interactorsSelecting.Contains(hand) && TryShoot(allowCalibration: false);
    }

    private bool TryShoot(bool allowCalibration = true)
    {
        if (_lastActivationFrame == Time.frameCount || muzzlePoint == null || !_grabInteractable.isSelected) return false;

        var ray = new Ray(muzzlePoint.position, muzzlePoint.forward);
        var selector = WallSelector.Instance;
        if (selector != null && !HasPlayArea())
        {
            if (allowCalibration && selector.CanSelect && Physics.Raycast(ray, out var wallHit, maxDistance, wallLayers, QueryTriggerInteraction.Ignore) &&
                wallHit.collider.TryGetComponent<ARPlane>(out var plane))
                selector.TrySelectWall(plane);
            return false;
        }

        var session = SessionManager.Instance;
        if (session == null || !session.BeginShot()) return false;
        _lastActivationFrame = Time.frameCount;
        try
        {
            PlayShotFeedback();
            if (Physics.Raycast(ray, out var hit, maxDistance, hitLayers, QueryTriggerInteraction.Ignore) &&
                hit.collider.TryGetComponent<IDamageable>(out var damageable))
                damageable.TakeDamage(1, hit.point);
        }
        finally
        {
            session.EndShot();
        }

        return true;
    }

    private static bool HasPlayArea()
    {
#if UNITY_EDITOR
        if (SessionManager.Instance != null && SessionManager.Instance.IsEditorSimulation) return true;
#endif
        return WallSelector.Instance != null && WallSelector.Instance.IsCalibrated;
    }

    private void PlayShotFeedback()
    {
        _flashTimer = tracerDuration;
        if (shootAudio != null) shootAudio.Play();

        if (_muzzleFlash == null && tracerRenderer != null)
        {
            _muzzleFlash = muzzlePoint.gameObject.AddComponent<LineRenderer>();
            _muzzleFlash.sharedMaterial = tracerRenderer.sharedMaterial;
            _muzzleFlash.positionCount = 2;
            _muzzleFlash.startColor = new Color(1f, 0.85f, 0.40f);
            _muzzleFlash.endColor = new Color(1f, 0.40f, 0.10f, 0f);
            _muzzleFlash.startWidth = shotFlashWidth;
            _muzzleFlash.endWidth = 0.002f;
            _muzzleFlash.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _muzzleFlash.receiveShadows = false;
        }

        UpdateMuzzleFlash();
    }

    private void UpdateMuzzleFlash()
    {
        if (_muzzleFlash == null) return;
        _muzzleFlash.enabled = _flashTimer > 0f && muzzlePoint != null;
        if (!_muzzleFlash.enabled) return;

        _muzzleFlash.SetPosition(0, muzzlePoint.position);
        _muzzleFlash.SetPosition(1, muzzlePoint.position + muzzlePoint.forward * 0.07f);
    }
}
