using System.Collections;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

public class EquipmentStand : MonoBehaviour
{
    [SerializeField] private XRGrabInteractable equipment;
    [SerializeField] private Transform dock;
    [SerializeField] private Transform viewer;

    private Rigidbody _body;
    private bool _returnPending;

    private void Awake()
    {
        if (equipment != null) _body = equipment.GetComponent<Rigidbody>();
    }

    private void OnEnable()
    {
        if (equipment != null) equipment.selectExited.AddListener(OnReleased);
    }

    private void OnDisable()
    {
        if (equipment != null) equipment.selectExited.RemoveListener(OnReleased);
        _returnPending = false;
    }

    private IEnumerator Start()
    {
        yield return null;
#if UNITY_EDITOR
        var menu = FindAnyObjectByType<QuickMenuUI>();
        bool useTrackedHead = menu != null && menu.UsesLink;
        const float trackingTimeout = 7f;
#else
        const bool useTrackedHead = true;
        const float trackingTimeout = 2f;
#endif
        if (useTrackedHead)
        {
            float deadline = Time.unscaledTime + trackingTimeout;
            while (Time.unscaledTime < deadline && !HasTrackedHead())
                yield return null;

            // Let the tracked pose driver apply the first valid pose before placing the stand.
            yield return null;
        }

        if (viewer != null && (!useTrackedHead || HasTrackedHead()))
        {
            Vector3 forward = Vector3.ProjectOnPlane(viewer.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            Vector3 position = viewer.position + forward * 0.65f + right * 0.40f - Vector3.up * 0.29f;
            transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward));
        }

        _returnPending = true;
    }

    private static bool HasTrackedHead()
    {
        var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
        return head.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked &&
            head.TryGetFeatureValue(CommonUsages.devicePosition, out _);
    }

    private void OnReleased(SelectExitEventArgs args) => _returnPending = true;

    private void LateUpdate()
    {
        if (!_returnPending || equipment == null || dock == null) return;
        _returnPending = false;
        if (equipment.isSelected) return;

        equipment.transform.SetPositionAndRotation(dock.position, dock.rotation);
        if (_body != null)
        {
            _body.position = dock.position;
            _body.rotation = dock.rotation;
        }
    }
}
