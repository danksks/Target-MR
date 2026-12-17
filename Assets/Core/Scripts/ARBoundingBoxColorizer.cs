using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
// Компонент требует наличия ARBoundingBox
[RequireComponent(typeof(ARBoundingBox))] public class ARBoundingBoxColorizer : MonoBehaviour { // Свойство для управления визуализацией границ public bool isVisualise { get => _meshRenderer.enabled; set => _meshRenderer.enabled = value; }
[SerializeField] private float defaultColorAlpha = 0.25f;

private Color _defaultColor;
private ARBoundingBox _boundingBox;
private MeshRenderer _meshRenderer;

 public bool isVisualise
    {
        get => _meshRenderer.enabled; 
          set => _meshRenderer.enabled = value; 
    }   


    private void Awake()
{
    _boundingBox = GetComponent<ARBoundingBox>();
    _meshRenderer = GetComponentInChildren<MeshRenderer>();

    if (_boundingBox == null || _meshRenderer == null)
    {
        Debug.LogError("ARBoundingBox или MeshRenderer компонент отсутствует.");
        return;
    }

    var defaultColor = GetColorByClassification(_boundingBox.classifications);
    defaultColor.a = defaultColorAlpha;
    _meshRenderer.material.color = defaultColor;

    _meshRenderer.transform.localScale = _boundingBox.size;
    _meshRenderer.enabled = isVisualise;
}

private static Color GetColorByClassification(BoundingBoxClassifications classification)
{
    return classification switch
    {
        BoundingBoxClassifications.Couch => Color.blue,
        BoundingBoxClassifications.Table => Color.yellow,
        BoundingBoxClassifications.Bed => Color.cyan,
        BoundingBoxClassifications.Lamp => Color.magenta,
        BoundingBoxClassifications.Plant => Color.green,
        BoundingBoxClassifications.Screen => Color.white,
        BoundingBoxClassifications.Storage => Color.red,
        BoundingBoxClassifications.None => Color.gray,
        BoundingBoxClassifications.Other => Color.gray,
        _ => Color.gray
    };
}
}
