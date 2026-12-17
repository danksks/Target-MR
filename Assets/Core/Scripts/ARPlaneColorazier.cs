using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
[RequireComponent(typeof(ARPlane))]
[RequireComponent(typeof(MeshRenderer))]
public class ARPlaneColorizer : MonoBehaviour
{
    private const float DEFAULT_COLOR_ALPHA = 0.25f; private bool _isVisualise = true; private Color _defaultColor;
    private ARPlane _arPlane;
    private MeshRenderer _meshRenderer;
    private LineRenderer _lineRenderer;
    private bool _eligibleWall;
    private bool _selectedWall;
    private MaterialPropertyBlock _colorProperties;
    private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

    public bool isVisualise
    {
        get => _isVisualise;
        set
        {
            _isVisualise = value;
            UpdateColor();
        }
    }

    private void Awake()
    {
        _arPlane = GetComponent<ARPlane>();
        _meshRenderer = GetComponent<MeshRenderer>();
        _lineRenderer = GetComponent<LineRenderer>();
        _colorProperties = new MaterialPropertyBlock();

        if (_arPlane == null || _meshRenderer == null)
        {
            Debug.LogError("ARPlane или MeshRenderer компонент отсутствует.");
            return;
        }

        UpdateColor();
        _arPlane.boundaryChanged += OnPlaneBoundaryChanged;
    }

    private void OnDestroy()
    {
        if (_arPlane != null)
        {
            _arPlane.boundaryChanged -= OnPlaneBoundaryChanged;
        }
    }

    private void OnPlaneBoundaryChanged(ARPlaneBoundaryChangedEventArgs eventArgs)
    {
        UpdateColor();
    }

    public void SetWallHighlight(bool eligible, bool selected)
    {
        if (_eligibleWall == eligible && _selectedWall == selected) return;
        _eligibleWall = eligible;
        _selectedWall = selected;
        UpdateColor();
    }

    private void UpdateColor()
    {
        if (_arPlane == null || _meshRenderer == null) return;
        _defaultColor = GetColorByClassification(_arPlane.classifications);
        _defaultColor.a = DEFAULT_COLOR_ALPHA;
        Color fill = _selectedWall ? new Color(0.1f, 0.75f, 0.35f, 0.12f) :
            _eligibleWall ? new Color(0.1f, 0.85f, 0.8f, 0.22f) :
            _isVisualise ? _defaultColor : Color.clear;
        _meshRenderer.GetPropertyBlock(_colorProperties);
        _colorProperties.SetColor(BaseColor, fill);
        _meshRenderer.SetPropertyBlock(_colorProperties);
        _meshRenderer.enabled = fill.a > 0f;

        if (_lineRenderer != null)
        {
            var outline = fill;
            outline.a = fill.a > 0f ? 1f : 0f;
            _lineRenderer.startColor = outline;
            _lineRenderer.endColor = outline;
            _lineRenderer.enabled = outline.a > 0f;
        }
    }

    private static Color GetColorByClassification(PlaneClassifications classifications)
    {
        return classifications switch
        {
            PlaneClassifications.Floor => Color.green,
            PlaneClassifications.WallFace => Color.white,
            PlaneClassifications.Ceiling => Color.red,
            PlaneClassifications.Table => Color.yellow,
            PlaneClassifications.Couch => Color.blue,
            PlaneClassifications.Seat => Color.blue,
            PlaneClassifications.SeatOfAnyType => Color.blue,
            PlaneClassifications.WallArt => new Color(1f, 0.4f, 0f), // оранжевый
            PlaneClassifications.DoorFrame => Color.magenta,
            PlaneClassifications.WindowFrame => Color.cyan,
            _ => Color.gray
        };
    }
}
