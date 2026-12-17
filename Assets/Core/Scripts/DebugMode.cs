using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;

[RequireComponent(typeof(ARPlaneManager))]
[RequireComponent(typeof(ARBoundingBoxManager))]
public class DebugMode : MonoBehaviour
{
    [SerializeField] private InputActionReference toggleSurfaceRenderingAction; // Действие ввода для переключения
    [SerializeField] private bool isVisualiseOnStart; // Начальное состояние визуализации

    private bool _isVisualise;
    private ARPlaneManager _planeManager;
    private ARBoundingBoxManager _boundingBoxManager;

    private void Awake()
    {
        _planeManager = GetComponent<ARPlaneManager>();
        _boundingBoxManager = GetComponent<ARBoundingBoxManager>();
        _isVisualise = isVisualiseOnStart;
    }

    public void OnEnable()
    {
        if (toggleSurfaceRenderingAction != null && toggleSurfaceRenderingAction.action != null)
        {
            toggleSurfaceRenderingAction.action.Enable();
            toggleSurfaceRenderingAction.action.started += OnToggleSurfaceRendering;
        }

        _planeManager.trackablesChanged.AddListener(OnPlanesChanged);
        _boundingBoxManager.trackablesChanged.AddListener(OnBoundingBoxesChanged);

        PlaneUpdateVisualisation();
        BoundingBoxUpdateVisualisation();
    }

    public void OnDisable()
    {
        if (toggleSurfaceRenderingAction != null && toggleSurfaceRenderingAction.action != null)
        {
            toggleSurfaceRenderingAction.action.started -= OnToggleSurfaceRendering;
            toggleSurfaceRenderingAction.action.Disable();
        }

        _planeManager.trackablesChanged.RemoveListener(OnPlanesChanged);
        _boundingBoxManager.trackablesChanged.RemoveListener(OnBoundingBoxesChanged);
    }

    private void OnPlanesChanged(ARTrackablesChangedEventArgs<ARPlane> arg0)
    {
        PlaneUpdateVisualisation();
    }

    private void OnBoundingBoxesChanged(ARTrackablesChangedEventArgs<ARBoundingBox> arg0)
    {
        BoundingBoxUpdateVisualisation();
    }

    private void OnToggleSurfaceRendering(InputAction.CallbackContext obj)
    {
        _isVisualise = !_isVisualise;
        PlaneUpdateVisualisation();
        BoundingBoxUpdateVisualisation();
    }

    private void PlaneUpdateVisualisation()
    {
        foreach (var arPlane in _planeManager.trackables)
        {
            if (arPlane.TryGetComponent(out ARPlaneColorizer arPlaneColorizer))
            {
                arPlaneColorizer.isVisualise = _isVisualise;
            }
        }
    }

    private void BoundingBoxUpdateVisualisation()
    {
        foreach (var arBoundingBox in _boundingBoxManager.trackables)
        {
            if (arBoundingBox.TryGetComponent(out ARBoundingBoxColorizer arBoundingBoxColorizer))
            {
                arBoundingBoxColorizer.isVisualise = _isVisualise;
            }
        }
    }
}