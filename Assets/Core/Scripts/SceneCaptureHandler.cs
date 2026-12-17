using System.Collections.Generic;
using TMPro;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Meta;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

public class SceneCaptureHandler : MonoBehaviour
{
    private const string ScenePermission = "com.oculus.permission.USE_SCENE";
    private const string CaptureExtension = "XR_FB_scene_capture";
    private const float InitialRoomWait = 4f;
    private const float RoomSettleTime = 1.5f;

    [SerializeField] private ARSession arSession;
    [SerializeField] private ARPlaneManager planeManager;
    [SerializeField] private ARBoundingBoxManager boundingBoxManager;
    [SerializeField] private AROcclusionManager occlusionManager;
    [SerializeField] private WallSelector wallSelector;
    [SerializeField] private TMP_Text diagnostics;
    [SerializeField] private TMP_Text editorRoomStatus;
    [SerializeField] private Shader roomOcclusionShader;

    private enum CaptureState { Idle, Opening, Scanning, Refreshing }

    private readonly HashSet<TrackableId> _previousPlanes = new();
    private Material _roomOcclusionMaterial;
    private Mesh _boxMesh;
    private Camera _viewCamera;
    private string _permissionStatus = "Checking";
    private string _captureStatus = "";
    private string _calibrationNotice = "";
    private string _lastScan = "-";
    private string _lastError = "-";
    private string _displayStatus = "Waiting for XR";
    private bool _permissionGranted;
    private bool _requestingPermission;
    private bool _applicationPaused;
    private bool _scanWhenReady;
    private bool _startPlayAfterCalibration;
    private CaptureState _capture;
    private float _captureDeadline;
    private float _roomQueryStart = -1f;
    private float _roomGeometryStart = -1f;
    private float _nextUpdate;
    private float _fps;
#if UNITY_ANDROID && !UNITY_EDITOR
    private bool _autoScanAttempted;
    private PermissionCallbacks _permissionCallbacks;
    private readonly List<XRDisplaySubsystem> _displays = new();
    private XRDisplaySubsystem _display;
    private bool _hasDisplayRate;
    private float _currentDisplayRate;
#endif

#if UNITY_EDITOR
    private string _editorStatus = "Editor XR mode is not initialized.";
    private bool _editorRoomReady;

    public void PrepareEditorMode(string status)
    {
        _permissionStatus = "Not used on Windows";
        _editorRoomReady = false;
        _permissionGranted = false;
        _displayStatus = "Windows Editor";
        if (arSession != null)
        {
            arSession.enabled = false;
            if (arSession.TryGetComponent<ARInputManager>(out var input)) input.enabled = false;
        }
        if (planeManager != null) planeManager.enabled = false;
        if (boundingBoxManager != null) boundingBoxManager.enabled = false;
        if (TryGetComponent<ARAnchorManager>(out var anchors)) anchors.enabled = false;
        if (occlusionManager != null) occlusionManager.enabled = false;
        SetEditorStatus(status);
    }

    public void SetEditorStatus(string status)
    {
        _editorStatus = status;
        SetCaptureStatus(status);
    }

    public void StartEditorLink(UnityEngine.XR.Management.XRLoader loader, bool useRoom, bool passthrough)
    {
        _displayStatus = passthrough ? "Link / Passthrough provider" : "Link / Virtual background";
        if (!useRoom)
        {
            SetEditorStatus("Headset Test: start from Main Menu. No room data required.");
            return;
        }

        bool sessionAvailable = loader.GetLoadedSubsystem<XRSessionSubsystem>() is MetaOpenXRSessionSubsystem;
        bool planesAvailable = loader.GetLoadedSubsystem<XRPlaneSubsystem>() != null;
        bool anchorsAvailable = loader.GetLoadedSubsystem<XRAnchorSubsystem>() != null;
        _editorRoomReady = sessionAvailable && planesAvailable && anchorsAvailable;
        _permissionGranted = _editorRoomReady;
        if (arSession != null)
        {
            arSession.enabled = sessionAvailable;
            if (arSession.TryGetComponent<ARInputManager>(out var input))
                input.enabled = loader.GetLoadedSubsystem<XRInputSubsystem>() != null;
        }
        if (planeManager != null) planeManager.enabled = sessionAvailable && planesAvailable;
        if (boundingBoxManager != null)
            boundingBoxManager.enabled = sessionAvailable && loader.GetLoadedSubsystem<XRBoundingBoxSubsystem>() != null;
        if (TryGetComponent<ARAnchorManager>(out var anchors)) anchors.enabled = sessionAvailable && anchorsAvailable;
        if (occlusionManager != null)
            occlusionManager.enabled = _editorRoomReady && loader.GetLoadedSubsystem<XROcclusionSubsystem>() != null;
        SetEditorStatus(_editorRoomReady ? "Waiting for room data over Link." :
            "Link is missing room or anchor support. Enable Spatial data in Link, or use Headset Test.");
    }
#endif

    private bool RoomTracked
    {
        get
        {
            if (_applicationPaused || !_permissionGranted || ARSession.state != ARSessionState.SessionTracking)
                return false;

            var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            return (!head.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || tracked) &&
                (!head.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState state) ||
                 (state & InputTrackingState.Position) != 0);
        }
    }
    private bool PlaneProviderRunning => planeManager != null && planeManager.enabled &&
        planeManager.subsystem != null && planeManager.subsystem.running;
    private bool RoomSettled => _roomGeometryStart >= 0f && Time.unscaledTime - _roomGeometryStart >= RoomSettleTime;

    public bool CanTrackAnchor => RoomTracked && _capture == CaptureState.Idle;
    public bool CanSelectWall => CanTrackAnchor && PlaneProviderRunning && RoomSettled &&
        !_requestingPermission && !_scanWhenReady;

    private void Start()
    {
        if (occlusionManager != null) _viewCamera = occlusionManager.GetComponent<Camera>();
#if UNITY_ANDROID && !UNITY_EDITOR
        CheckPermission(true);
#elif !UNITY_EDITOR
        _permissionGranted = true;
        if (planeManager != null) planeManager.enabled = true;
        if (boundingBoxManager != null) boundingBoxManager.enabled = true;
#endif
        RefreshStatus();
    }

    private void Update()
    {
        if (Time.unscaledDeltaTime > 0f)
            _fps = Mathf.Lerp(_fps, 1f / Time.unscaledDeltaTime, 0.05f);

        if (Time.unscaledTime < _nextUpdate)
            return;

        _nextUpdate = Time.unscaledTime + 0.25f;
#if UNITY_ANDROID && !UNITY_EDITOR
        UpdateDisplayRate();
#endif
        RefreshStatus();
    }

    public void OpenCalibration(bool playAfterCalibration)
    {
        _startPlayAfterCalibration = playAfterCalibration;
        ClearCalibrationNotice();
        RefreshStatus();
    }

    public void CloseCalibration()
    {
        _scanWhenReady = false;
        _startPlayAfterCalibration = false;
    }

    public void ClearCalibrationNotice() => _calibrationNotice = "";

    public void RequestSceneCapture()
    {
        if (_capture != CaptureState.Idle || _scanWhenReady)
            return;

        ClearCalibrationNotice();
#if UNITY_EDITOR
        if (!_editorRoomReady || !OpenXRRuntime.IsExtensionEnabled(CaptureExtension))
        {
            ReportError("Room capture is unavailable over Link. Complete Space Setup on the headset, then re-enter Play.");
            return;
        }
#endif
        _scanWhenReady = true;
        _captureDeadline = Time.unscaledTime + 12f;
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!_permissionGranted) CheckPermission(true);
#endif
        RefreshStatus();
    }

    private void StartCapture(MetaOpenXRSessionSubsystem session)
    {
        _scanWhenReady = false;
        if (!OpenXRRuntime.IsExtensionEnabled(CaptureExtension) || !session.TryRequestSceneCapture())
        {
            _lastScan = "Request refused";
            ReportError("Quest could not open Space Setup. Try Scan room again or open Space Setup in Quest settings.");
            return;
        }

        _previousPlanes.Clear();
        if (PlaneProviderRunning)
            foreach (var plane in planeManager.trackables)
                if (plane.trackingState == TrackingState.Tracking) _previousPlanes.Add(plane.trackableId);
        _capture = CaptureState.Opening;
        _captureDeadline = Time.unscaledTime + 12f;
        _lastScan = "Requested";
        wallSelector?.ResetSelection();
    }

    private void OnApplicationPause(bool paused)
    {
        _applicationPaused = paused;
        if (paused)
        {
            if (_capture == CaptureState.Opening) _capture = CaptureState.Scanning;
            return;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        if (!_requestingPermission) CheckPermission(false);
#endif
        if (_capture == CaptureState.Scanning)
        {
            _capture = CaptureState.Refreshing;
            _roomQueryStart = -1f;
            _roomGeometryStart = -1f;
            _captureDeadline = Time.unscaledTime + 10f;
        }
    }

    private void RefreshStatus()
    {
        if (!RoomTracked || !PlaneProviderRunning)
            _roomQueryStart = -1f;
        else if (_roomQueryStart < 0f)
            _roomQueryStart = Time.unscaledTime;

        int planes = CountPlanes(out bool hasNewPlane);
        if (_roomQueryStart < 0f || planes == 0)
            _roomGeometryStart = -1f;
        else if (_roomGeometryStart < 0f)
            _roomGeometryStart = Time.unscaledTime;

        int boxes = CountBoxes();
        UpdateCapture(planes, hasNewPlane);
        int walls = wallSelector != null ? wallSelector.RefreshWallHighlights(CanSelectWall) : 0;
        SetCaptureStatus(GetCaptureStatus(planes, walls));

        if (diagnostics == null)
            return;

        string anchor = wallSelector != null ? wallSelector.AnchorStatus : "-";
        string game = SessionManager.Instance != null ? SessionManager.Instance.Status : "-";
        string depth = occlusionManager != null && occlusionManager.subsystem != null &&
            occlusionManager.subsystem.running ? occlusionManager.currentEnvironmentDepthMode.ToString() : "off";
        string display = _displayStatus;
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_hasDisplayRate) display += $" | Actual {_currentDisplayRate:F0} Hz";
#endif
        diagnostics.text = $"AR {ARSession.state} | USE_SCENE {_permissionStatus}\n" +
            $"Planes {planes} | Boxes {boxes} | Walls {walls}\n{_captureStatus}\nScan: {_lastScan}\n" +
            $"Anchor {anchor} | Game {game}\nDepth input {depth} | FPS {_fps:F0} | {display}\nLast MR error: {_lastError}";
    }

    private void UpdateCapture(int planes, bool hasNewPlane)
    {
        float now = Time.unscaledTime;
        if (_capture == CaptureState.Opening && now >= _captureDeadline)
        {
            _capture = CaptureState.Idle;
            _lastScan = "Did not open";
            ReportError("Space Setup did not open. Try Scan room again.");
        }

        if (_capture == CaptureState.Refreshing)
        {
            bool receivedData = RoomTracked && RoomSettled && hasNewPlane;
            if (!receivedData && now < _captureDeadline) return;

            _capture = CaptureState.Idle;
            _lastScan = receivedData ? "New room data received" :
                planes > 0 ? "Existing room available. Scan result unknown" : "No room data returned";
            if (!receivedData && planes == 0)
                _calibrationNotice = "No room data found. Select Scan room to retry, or go back.";
            _previousPlanes.Clear();
        }

        if (_capture != CaptureState.Idle || _requestingPermission)
            return;

#if UNITY_ANDROID && !UNITY_EDITOR
        if (!_autoScanAttempted && !_scanWhenReady && wallSelector != null && wallSelector.SelectionEnabled &&
            !wallSelector.IsCalibrated && planes == 0 && _roomQueryStart >= 0f && now - _roomQueryStart >= InitialRoomWait)
        {
            _scanWhenReady = true;
            _captureDeadline = now + 12f;
        }
#endif
        if (!_scanWhenReady) return;

        if (RoomTracked && arSession != null && arSession.subsystem is MetaOpenXRSessionSubsystem session && session.running)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _autoScanAttempted = true;
#endif
            StartCapture(session);
        }
        else if (now >= _captureDeadline)
        {
            _scanWhenReady = false;
            ReportError("Meta AR did not become ready. Check room access and try Scan room again.");
        }
    }

    private string GetCaptureStatus(int planes, int walls)
    {
        switch (_capture)
        {
            case CaptureState.Opening: return "Opening Quest Space Setup…";
            case CaptureState.Scanning: return "Complete or cancel Space Setup on the headset.";
            case CaptureState.Refreshing: return "Waiting for room data…";
        }

#if UNITY_EDITOR
        if (!_editorRoomReady) return _editorStatus;
#endif
        if (_requestingPermission) return "Allow room access in Quest.";
        if (!_permissionGranted) return "Room access unavailable. Retry with Scan room.";
        if (_scanWhenReady) return "Waiting for Meta AR to start Space Setup…";
        if (wallSelector != null && wallSelector.IsCalibrated)
            return wallSelector.IsReady ? "Wall ready. Select Play to begin." : "Tracking lost. Look at the calibrated wall.";
        if (wallSelector != null && wallSelector.IsAnchoring) return "Finding the selected wall…";
        if (ARSession.state == ARSessionState.Unsupported)
            return "Spatial tracking is unavailable. Check Quest settings and restart Target.";
        if (!RoomTracked) return "Waiting for MR tracking. Put on the headset and look around.";
        if (!PlaneProviderRunning) return "Looking for room surfaces…";
        if (planes == 0)
        {
#if UNITY_EDITOR
            return "No room data over Link. Enable Spatial data and complete Quest Space Setup.";
#else
            return Time.unscaledTime - _roomQueryStart < InitialRoomWait ? "Looking for saved room data…" :
                "No room data. Select Scan room.";
#endif
        }

        if (!RoomSettled) return "Loading room surfaces and furniture…";
        if (walls == 0) return "No clear wall fits the play area. If the room changed, select Scan room.";
        return _startPlayAfterCalibration
            ? "Select a highlighted wall to begin. Aim and pinch to use your hand."
            : "Select a highlighted wall to calibrate. Aim and pinch to use your hand.";
    }

    private int CountPlanes(out bool hasNewPlane)
    {
        hasNewPlane = false;
        int count = 0;
        if (PlaneProviderRunning)
            foreach (var plane in planeManager.trackables)
            {
                if (plane.trackingState != TrackingState.Tracking || plane.subsumedBy != null) continue;
                count++;
                if (_capture == CaptureState.Refreshing && !_previousPlanes.Contains(plane.trackableId))
                    hasNewPlane = true;
            }
        return count;
    }

    private int CountBoxes()
    {
        int count = 0;
        if (boundingBoxManager != null && boundingBoxManager.enabled)
            foreach (var box in boundingBoxManager.trackables)
                if (box.trackingState == TrackingState.Tracking) count++;
        return count;
    }

    private void SetCaptureStatus(string message)
    {
        if (_captureStatus != message)
        {
            _captureStatus = message;
            Debug.Log($"[Target MR] {message}", this);
        }
        UpdateCalibrationText();
    }

    private void UpdateCalibrationText()
    {
        if (editorRoomStatus == null) return;
        string message = string.IsNullOrEmpty(_calibrationNotice) || _capture != CaptureState.Idle ?
            _captureStatus : _calibrationNotice;
        if (editorRoomStatus.text != message) editorRoomStatus.text = message;
    }

    public void ReportError(string message)
    {
        _lastError = message;
        _calibrationNotice = message;
        UpdateCalibrationText();
        Debug.LogWarning($"[Target MR] {message}", this);
    }

    private void LateUpdate()
    {
        if (!CanSelectWall || roomOcclusionShader == null || _viewCamera == null) return;

        if (_roomOcclusionMaterial == null) _roomOcclusionMaterial = new Material(roomOcclusionShader);
        var render = new RenderParams(_roomOcclusionMaterial)
        {
            camera = _viewCamera,
            shadowCastingMode = ShadowCastingMode.Off,
            motionVectorMode = MotionVectorGenerationMode.ForceNoMotion
        };

        // Write the room's depth before regular opaque and transparent objects.
        foreach (var plane in planeManager.trackables)
            if (plane.trackingState == TrackingState.Tracking && plane.subsumedBy == null &&
                plane.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh != null)
                Graphics.RenderMesh(render, filter.sharedMesh, 0, filter.transform.localToWorldMatrix);

        if (boundingBoxManager == null || !boundingBoxManager.enabled) return;
        foreach (var box in boundingBoxManager.trackables)
        {
            if (box.trackingState != TrackingState.Tracking) continue;
            if (_boxMesh == null)
            {
                var filter = box.GetComponentInChildren<MeshFilter>(true);
                if (filter != null) _boxMesh = filter.sharedMesh;
            }
            if (_boxMesh != null)
                Graphics.RenderMesh(render, _boxMesh, 0, box.transform.localToWorldMatrix * Matrix4x4.Scale(box.size));
        }
    }

    private void OnDestroy()
    {
        if (_roomOcclusionMaterial != null) Destroy(_roomOcclusionMaterial);
#if UNITY_ANDROID && !UNITY_EDITOR
        ReleasePermissionCallbacks();
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    private void CheckPermission(bool request)
    {
        if (Permission.HasUserAuthorizedPermission(ScenePermission))
        {
            SetPermission(true, "Granted");
            return;
        }

        if (_requestingPermission) return;
        if (!request)
        {
            SetPermission(false, "Not granted");
            return;
        }

        if (_permissionGranted) SetPermission(false, "Not granted");
        _requestingPermission = true;
        _permissionStatus = "Requesting";
        _permissionCallbacks = new PermissionCallbacks();
        _permissionCallbacks.PermissionGranted += RoomAccessGranted;
        _permissionCallbacks.PermissionDenied += RoomAccessDenied;
        Permission.RequestUserPermission(ScenePermission, _permissionCallbacks);
    }

    private void RoomAccessGranted(string permission)
    {
        SetPermission(true, "Granted");
        if (_scanWhenReady) _captureDeadline = Time.unscaledTime + 12f;
    }

    private void RoomAccessDenied(string permission)
    {
        _scanWhenReady = false;
        SetPermission(false, "Denied");
        ReportError("Room access denied. Use Scan room to retry or enable spatial data access in Quest settings.");
    }

    private void ReleasePermissionCallbacks()
    {
        if (_permissionCallbacks == null) return;
        _permissionCallbacks.PermissionGranted -= RoomAccessGranted;
        _permissionCallbacks.PermissionDenied -= RoomAccessDenied;
        _permissionCallbacks = null;
    }

    private void SetPermission(bool granted, string status)
    {
        if (_permissionGranted != granted) _roomQueryStart = -1f;
        _permissionGranted = granted;
        _permissionStatus = status;
        _requestingPermission = false;
        ReleasePermissionCallbacks();
        var loader = UnityEngine.XR.Management.XRGeneralSettings.Instance?.Manager?.activeLoader;
        if (planeManager != null) planeManager.enabled = granted && loader?.GetLoadedSubsystem<XRPlaneSubsystem>() != null;
        if (boundingBoxManager != null)
            boundingBoxManager.enabled = granted && loader?.GetLoadedSubsystem<XRBoundingBoxSubsystem>() != null;
        if (occlusionManager != null)
            occlusionManager.enabled = granted && loader?.GetLoadedSubsystem<XROcclusionSubsystem>() != null;
    }

    private void UpdateDisplayRate()
    {
        if (_display == null)
        {
            SubsystemManager.GetSubsystems(_displays);
            foreach (var display in _displays)
            {
                if (!display.running)
                    continue;

                _display = display;
                _displayStatus = "90 Hz unavailable";
                if (display.TryGetSupportedDisplayRefreshRates(Allocator.Temp, out var rates))
                {
                    using (rates)
                        foreach (float rate in rates)
                            if (Mathf.Abs(rate - 90f) < 0.1f)
                            {
                                _displayStatus = display.TryRequestDisplayRefreshRate(rate) ? "90 Hz requested" : "90 Hz rejected";
                                break;
                            }
                }
                Debug.Log($"[Target MR] {_displayStatus}", this);
                break;
            }
        }

        _hasDisplayRate = _display != null && _display.TryGetDisplayRefreshRate(out _currentDisplayRate);
    }
#endif
}
