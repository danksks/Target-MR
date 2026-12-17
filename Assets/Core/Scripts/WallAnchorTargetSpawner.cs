using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

public class WallAnchorTargetSpawner : MonoBehaviour
{
    [Header("Input Actions")]
    [SerializeField] private InputActionReference spawnAction;

    [Header("Ray Settings")]
    [SerializeField] private Transform rayOriginTransform; // Точка вылета луча (Right Controller или Near-Far Interactor)
    [SerializeField] private float maxRayDistance = 30f;
    [SerializeField] private LayerMask hitLayers = ~0;

    [Header("Managers")]
    [SerializeField] private ARAnchorManager anchorManager;

    [Header("Filter & Prefab")]
    [SerializeField] private PlaneClassifications targetPlaneClassification = PlaneClassifications.WallFace;
    [SerializeField] private GameObject targetPrefab;

    private SaveAndLoadAnchorIdsToFile _saveAndLoadAnchorIds;
    private bool _isLoaded;

    private void Awake()
    {
        _saveAndLoadAnchorIds = new SaveAndLoadAnchorIdsToFile();
    }

    private void OnEnable()
    {
        if (spawnAction != null && spawnAction.action != null)
        {
            spawnAction.action.Enable();
            spawnAction.action.performed += OnSpawn;
        }
    }

    private void OnDisable()
    {
        if (spawnAction != null && spawnAction.action != null)
        {
            spawnAction.action.performed -= OnSpawn;
            spawnAction.action.Disable();
        }
    }

    private void Start()
    {
        LoadAnchors();
    }

    private async void OnSpawn(InputAction.CallbackContext context)
    {
        if (rayOriginTransform == null) return;

        Ray ray = new Ray(rayOriginTransform.position, rayOriginTransform.forward);

        if (Physics.Raycast(ray, out RaycastHit raycastHit, maxRayDistance, hitLayers))
        {
            // Проверяем: попал ли луч в распознанную AR-плоскость и является ли она стеной (WallFace)
            if (raycastHit.transform.TryGetComponent(out ARPlane arPlane) &&
                (arPlane.classifications & targetPlaneClassification) != 0)
            {
                var hitPose = new Pose(raycastHit.point, Quaternion.LookRotation(raycastHit.normal));
                var addAnchorResult = await anchorManager.TryAddAnchorAsync(hitPose);

                if (!addAnchorResult.status.IsSuccess())
                {
                    Debug.LogWarning("[AnchorSpawner] Не удалось создать якорь на стене.");
                    return;
                }

                var arAnchor = addAnchorResult.value;
                var spawnedTarget = Instantiate(targetPrefab, arAnchor.pose.position, arAnchor.pose.rotation);

                // Привязываем объект дочерним к якорю, чтобы он не смещался в пространстве
                spawnedTarget.transform.SetParent(arAnchor.transform);
                spawnedTarget.name = "SpawnedTarget";

                await anchorManager.TrySaveAnchorAsync(arAnchor);
                await _saveAndLoadAnchorIds.SaveAnchorIdAsync(arAnchor.trackableId);
                Debug.Log($"[AnchorSpawner] Мишень создана и привязана к якорю {arAnchor.trackableId} на стене.");
            }
        }
    }

    private async void LoadAnchors()
    {
        if (_isLoaded) return;
        _isLoaded = true;

        var anchorIds = await _saveAndLoadAnchorIds.LoadSavedAnchorIdsAsync();
        if (anchorIds == null) return;

        foreach (var anchorId in anchorIds)
        {
            var loadAnchorResult = await anchorManager.TryLoadAnchorAsync(anchorId);
            if (loadAnchorResult.status.IsSuccess())
            {
                var arAnchor = loadAnchorResult.value;
                var spawnedTarget = Instantiate(targetPrefab, arAnchor.pose.position, arAnchor.pose.rotation);
                spawnedTarget.transform.SetParent(arAnchor.transform);
                spawnedTarget.name = "SpawnedTarget";
            }
        }
    }
}