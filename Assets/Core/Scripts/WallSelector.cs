using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

[DefaultExecutionOrder(-50)]
public class WallSelector : MonoBehaviour
{
    public static WallSelector Instance { get; private set; }

    [SerializeField] private ARPlaneManager planeManager;
    [SerializeField] private ARAnchorManager anchorManager;
    [SerializeField] private ARBoundingBoxManager boundingBoxManager;
    [SerializeField] private SceneCaptureHandler sceneCapture;
    [SerializeField] private float horizontalMargin = 0.25f;
    [SerializeField] private float verticalMargin = 0.25f;

    private const float MinimumWidth = 0.7f;
    private const float MinimumHeight = 0.6f;
    private const float FurnitureClearance = 0.10f;
    private const float FurnitureDepth = 0.40f;
    private const float AnchorTimeout = 12f;

    public event Action OnWallReady;
    public ARPlane SelectedPlane { get; private set; }
    public Vector2 SafeAreaSize { get; private set; }
    public bool IsCalibrated => _areaRoot != null && _wallAnchor != null;
    public bool IsReady => IsCalibrated && AnchorIsTracking;
    public bool SelectionEnabled { get; set; } = true;
    public bool IsAnchoring => _creatingAnchor || (_wallAnchor != null && _areaRoot == null);
    public bool CanSelect => SelectionEnabled && !IsCalibrated && !IsAnchoring &&
        (sceneCapture == null || sceneCapture.CanSelectWall);
    public string AnchorStatus => IsCalibrated ? (IsReady ? "Tracking" : "Tracking lost") : _anchorStatus;

    private bool AnchorIsTracking => _wallAnchor != null && _wallAnchor.trackingState == TrackingState.Tracking &&
        (sceneCapture == null || sceneCapture.CanTrackAnchor);

    private readonly List<Rect> _obstacles = new();
    private readonly List<float> _edges = new();
    private ARAnchor _wallAnchor;
    private Transform _areaRoot;
    private int _calibrationVersion;
    private bool _creatingAnchor;
    private float _anchorDeadline;
    private string _anchorStatus = "None";

    private void Awake() => Instance = this;

    private void OnDestroy()
    {
        ++_calibrationVersion;
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        if (_wallAnchor == null && SafeAreaSize != Vector2.zero)
        {
            ResetSelection();
            ReportError("The wall anchor was removed. Select the wall again.");
            return;
        }

        if (_areaRoot == null && AnchorIsTracking)
        {
            _areaRoot = new GameObject("Wall Play Area").transform;
            _areaRoot.SetParent(_wallAnchor.transform, false);
            OnWallReady?.Invoke();
        }
        else if (IsAnchoring && Time.unscaledTime >= _anchorDeadline)
        {
            ResetSelection();
            ReportError("The wall anchor did not begin tracking. Select the wall again.");
        }

        if (!IsCalibrated || _areaRoot.gameObject.activeSelf == IsReady) return;
        bool tracking = IsReady;
        SessionManager.Instance?.SetWallTracking(tracking);
        _areaRoot.gameObject.SetActive(tracking);
        if (tracking) OnWallReady?.Invoke();
    }

    public int RefreshWallHighlights(bool available)
    {
        if (planeManager == null || !planeManager.enabled)
            return 0;

        Vector2 minSize = GetMinimumAreaSize();
        int count = 0;
        foreach (var plane in planeManager.trackables)
        {
            bool eligible = available && TryGetArea(plane, minSize, out _);
            if (eligible) count++;
            bool selectable = eligible && CanSelect;
            if (plane.TryGetComponent<ARPlaneColorizer>(out var visual))
                visual.SetWallHighlight(selectable, plane == SelectedPlane && IsReady && SelectionEnabled);
            if (plane.TryGetComponent<WallCalibrationInteractable>(out var interactable))
                interactable.enabled = selectable;
        }

        return count;
    }

    public bool TrySelectWall(ARPlane plane)
    {
        if (!CanSelect || !TryGetArea(plane, GetMinimumAreaSize(), out var area))
            return false;

        if (anchorManager == null || !anchorManager.enabled ||
            anchorManager.subsystem == null || !anchorManager.subsystem.running)
        {
            ReportError("Anchor provider is not ready.");
            return false;
        }

        sceneCapture?.ClearCalibrationNotice();
        CreateAnchor(plane, area);
        return true;
    }

    private async void CreateAnchor(ARPlane plane, Rect area)
    {
        _creatingAnchor = true;
        int version = ++_calibrationVersion;
        _anchorDeadline = Time.unscaledTime + AnchorTimeout;
        _anchorStatus = "Creating";
        var center = plane.transform.TransformPoint(new Vector3(area.center.x, 0f, area.center.y));
        var orientation = plane.transform.rotation;
        var view = Camera.main;
        if (view != null && Vector3.Dot(orientation * Vector3.up, view.transform.position - center) < 0f)
            orientation *= Quaternion.AngleAxis(180f, Vector3.forward);

        try
        {
            var result = await anchorManager.TryAddAnchorAsync(new Pose(center, orientation));
            if (this == null || version != _calibrationVersion || plane == null || plane.subsumedBy != null ||
                (sceneCapture != null && !sceneCapture.CanSelectWall))
            {
                if (result.status.IsSuccess() && result.value != null)
                    RemoveAnchor(result.value);
                if (this != null && version == _calibrationVersion)
                    _anchorStatus = "Canceled. Select a wall again.";
                return;
            }

            if (!result.status.IsSuccess() || result.value == null)
            {
                ReportError($"Anchor request failed ({result.status}). Select the wall again.");
                return;
            }

            _wallAnchor = result.value;
            SelectedPlane = plane;
            SafeAreaSize = area.size;
            _anchorStatus = "Waiting for anchor tracking";
        }
        catch (Exception exception)
        {
            if (this != null && version == _calibrationVersion)
                ReportError($"Anchor error: {exception.Message}");
        }
        finally
        {
            if (version == _calibrationVersion) _creatingAnchor = false;
        }
    }

    public bool TryRestartSession(SessionMode mode = SessionMode.Campaign, bool tutorialUsesHands = false)
    {
        var session = SessionManager.Instance;
        if (!IsReady || session == null) return false;
        session.StartSession(_areaRoot, SafeAreaSize, mode, tutorialUsesHands);
        return session.IsRunning;
    }

    public void ResetSelection()
    {
        ++_calibrationVersion;
        _creatingAnchor = false;
        SessionManager.Instance?.StopSession();
        if (_wallAnchor != null) RemoveAnchor(_wallAnchor);
        _wallAnchor = null;
        _areaRoot = null;
        SelectedPlane = null;
        SafeAreaSize = Vector2.zero;
        _anchorStatus = "None";
        RefreshWallHighlights(sceneCapture == null || sceneCapture.CanSelectWall);
    }

    private void RemoveAnchor(ARAnchor anchor)
    {
        if (anchor == null) return;
        if (anchorManager == null || anchorManager.subsystem == null ||
            !anchorManager.subsystem.running || !anchorManager.TryRemoveAnchor(anchor))
            Destroy(anchor.gameObject);
    }

    private void ReportError(string message)
    {
        _anchorStatus = message;
        if (sceneCapture != null) sceneCapture.ReportError(message);
        else Debug.LogWarning($"[Target MR] {message}", this);
    }

    private static Vector2 GetMinimumAreaSize() => Vector2.Max(new Vector2(MinimumWidth, MinimumHeight),
        SessionManager.Instance != null ? SessionManager.Instance.GetRequiredWallSize() : Vector2.zero);

    private bool TryGetArea(ARPlane plane, Vector2 minimum, out Rect area)
    {
        area = default;
        if (plane == null || plane.trackingState != TrackingState.Tracking || plane.subsumedBy != null ||
            plane.alignment != PlaneAlignment.Vertical ||
            (plane.classifications & PlaneClassifications.WallFace) == 0)
            return false;

        Vector2 center = plane.centerInPlaneSpace;
        Vector2 margin = Vector2.Max(Vector2.zero, new Vector2(horizontalMargin, verticalMargin));
        Vector2 half = plane.size * 0.5f - margin;
        if (half.x * 2f < minimum.x || half.y * 2f < minimum.y)
            return false;

        if (!ContainsArea(plane, CenteredRect(center, half + margin)))
        {
            // Search centred rectangles inside the outline, preserving the configured clearance.
            float lower = 0f, upper = 1f;
            for (int i = 0; i < 10; i++)
            {
                float middle = (lower + upper) * 0.5f;
                if (ContainsArea(plane, CenteredRect(center, half * middle + margin))) lower = middle;
                else upper = middle;
            }
            half *= lower;
        }
        area = CenteredRect(center, half);

        _obstacles.Clear();
        if (boundingBoxManager != null && boundingBoxManager.enabled)
            foreach (var box in boundingBoxManager.trackables)
                if (TryGetFurnitureOverlap(plane.transform, box, out var blocked) && blocked.Overlaps(area))
                    _obstacles.Add(blocked);

        if (_obstacles.Count > 0) area = LargestClearArea(area, minimum);
        return area.width >= minimum.x && area.height >= minimum.y;
    }

    private static Rect CenteredRect(Vector2 center, Vector2 half) =>
        Rect.MinMaxRect(center.x - half.x, center.y - half.y, center.x + half.x, center.y + half.y);

    private static bool ContainsArea(ARPlane plane, Rect area)
    {
        var boundary = plane.boundary;
        if (!boundary.IsCreated || boundary.Length < 3) return true;
        if (!ContainsPoint(boundary, area.min) || !ContainsPoint(boundary, area.max) ||
            !ContainsPoint(boundary, new Vector2(area.xMin, area.yMax)) ||
            !ContainsPoint(boundary, new Vector2(area.xMax, area.yMin)))
            return false;

        // A concave outline can enter the rectangle even when all four corners are inside.
        const float tolerance = 0.001f;
        for (int i = 0, j = boundary.Length - 1; i < boundary.Length; j = i++)
        {
            Vector2 start = boundary[j], segment = boundary[i] - start;
            float enter = 0f, exit = 1f;
            if (ClipSegment(start.x, segment.x, area.xMin + tolerance, area.xMax - tolerance, ref enter, ref exit) &&
                ClipSegment(start.y, segment.y, area.yMin + tolerance, area.yMax - tolerance, ref enter, ref exit))
                return false;
        }
        return true;
    }

    private static bool ClipSegment(float start, float delta, float min, float max, ref float enter, ref float exit)
    {
        if (Mathf.Abs(delta) < 0.00001f) return start >= min && start <= max;
        float first = (min - start) / delta, last = (max - start) / delta;
        enter = Mathf.Max(enter, Mathf.Min(first, last));
        exit = Mathf.Min(exit, Mathf.Max(first, last));
        return enter <= exit;
    }

    private static bool ContainsPoint(Unity.Collections.NativeArray<Vector2> boundary, Vector2 point)
    {
        bool inside = false;
        for (int i = 0, j = boundary.Length - 1; i < boundary.Length; j = i++)
        {
            Vector2 a = boundary[i], b = boundary[j];
            Vector2 edge = b - a, relative = point - a;
            float lengthSquared = edge.sqrMagnitude;
            float along = Vector2.Dot(edge, relative);
            if (lengthSquared > 0f && along >= 0f && along <= lengthSquared &&
                Mathf.Abs(edge.x * relative.y - edge.y * relative.x) <= 0.001f * Mathf.Sqrt(lengthSquared))
                return true;

            if ((a.y > point.y) != (b.y > point.y) &&
                point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                inside = !inside;
        }
        return inside;
    }

    private static bool TryGetFurnitureOverlap(Transform plane, ARBoundingBox box, out Rect blocked)
    {
        blocked = default;
        if (box.trackingState != TrackingState.Tracking)
            return false;

        var min = Vector3.one * float.PositiveInfinity;
        var max = Vector3.one * float.NegativeInfinity;
        var half = box.size * 0.5f;
        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? -half.x : half.x,
                (i & 2) == 0 ? -half.y : half.y, (i & 4) == 0 ? -half.z : half.z);
            var p = plane.InverseTransformPoint(box.transform.TransformPoint(corner));
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }

        if (min.y > FurnitureDepth || max.y < -FurnitureDepth)
            return false;

        blocked = Rect.MinMaxRect(min.x - FurnitureClearance, min.z - FurnitureClearance,
            max.x + FurnitureClearance, max.z + FurnitureClearance);
        return true;
    }

    private Rect LargestClearArea(Rect wall, Vector2 minimum)
    {
        _edges.Clear();
        _edges.Add(wall.xMin);
        _edges.Add(wall.xMax);
        foreach (var obstacle in _obstacles)
        {
            _edges.Add(Mathf.Max(obstacle.xMin, wall.xMin));
            _edges.Add(Mathf.Min(obstacle.xMax, wall.xMax));
        }
        _edges.Sort();
        _obstacles.Sort((a, b) => a.yMin.CompareTo(b.yMin));

        // A maximal free rectangle can extend to a wall edge or an obstacle edge.
        Rect best = default;
        for (int i = 0; i < _edges.Count - 1; i++)
        for (int j = i + 1; j < _edges.Count; j++)
        {
            float left = _edges[i], right = _edges[j];
            if (right - left < minimum.x) continue;

            float bottom = wall.yMin;
            foreach (var obstacle in _obstacles)
            {
                if (obstacle.xMax <= left || obstacle.xMin >= right) continue;
                Consider(ref best, left, bottom, right, obstacle.yMin, minimum);
                bottom = Mathf.Max(bottom, obstacle.yMax);
                if (bottom >= wall.yMax) break;
            }
            Consider(ref best, left, bottom, right, wall.yMax, minimum);
        }
        return best;
    }

    private static void Consider(ref Rect best, float left, float bottom, float right, float top, Vector2 minimum)
    {
        var candidate = Rect.MinMaxRect(left, bottom, right, top);
        if (candidate.width >= minimum.x && candidate.height >= minimum.y &&
            candidate.width * candidate.height > best.width * best.height)
            best = candidate;
    }
}
