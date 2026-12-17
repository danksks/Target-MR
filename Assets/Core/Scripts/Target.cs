using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

public class Target : MonoBehaviour, IDamageable
{
    private const float OuterRadius = 0.5f;
    private const float IndicatorRadius = 0.56f;
    private const float HighlightFootprint = 0.58f;
    private const float WallClearance = 0.035f;

    [Header("Score Radii (Local XZ)")]
    [SerializeField] private float[] radii = { 0.05f, 0.12f, 0.20f };
    [SerializeField] private Material ringMaterial;
    [Header("Countdown")]
    [SerializeField] private Canvas countdownCanvas;
    [SerializeField] private Image countdownFill;
    [SerializeField] private Color countdownColor = new Color32(101, 231, 244, 255);
    [SerializeField] private Color countdownWarning = new Color32(255, 158, 66, 255);
    private bool _timed;

    private TargetMotion _motion;
    private float _speed;
    private float _verticalRate;
    private float _phase;
    private float _amplitude;
    private Vector3 _center;
    private Vector2 _travel;
    private Vector3 _origin;
    private double _startTime;
    private static double MotionTime => SessionManager.Instance?.GameTime ?? Time.timeAsDouble;
    private bool _isVisible;

    private Renderer[] _renderers;
    private Collider _collider;
    private LineRenderer _indicator;
    private readonly List<GameObject> _activeMarks = new();
    private static readonly int[] Scores = { 100, 75, 50, 25 };

    private void Awake()
    {
        _renderers = System.Array.FindAll(GetComponentsInChildren<Renderer>(), renderer => renderer.enabled);
        _collider = System.Array.Find(GetComponents<Collider>(), collider => collider.enabled);
    }

    public static Vector2 GetFootprint(Vector3 baseScale, float scale, bool highlight)
    {
        float diameter = 2f * (highlight ? HighlightFootprint : OuterRadius);
        return new Vector2(baseScale.x, baseScale.z) * (diameter * Mathf.Max(0.01f, scale));
    }

    public void Activate(float laneCenter, Vector2 laneSize, Vector2 position, LevelData data,
        int index, bool reserveHighlight, Vector3 baseScale)
    {
        _timed = data.IsTimed;
        _motion = _timed ? data.visibleMotion : data.moveMode;
        if (_motion == TargetMotion.Cross)
            _motion = index == 0 ? TargetMotion.Horizontal : TargetMotion.Vertical;
        SetCountdown(1f);
        _speed = index == 1 && data.secondTargetSpeed > 0f ? data.secondTargetSpeed : data.speed;
        _verticalRate = data.verticalRate;
        _phase = index * data.phaseOffset;
        _startTime = MotionTime;
        _center = new Vector3(laneCenter, WallClearance, 0f);

        // Reserve room for the entire target (and its highlight) before placing its centre.
        float radius = reserveHighlight ? HighlightFootprint : OuterRadius;
        float maxScale = Mathf.Min(laneSize.x / (2f * radius * baseScale.x),
            laneSize.y / (2f * radius * baseScale.z));
        float scale = Mathf.Min(Mathf.Max(0.01f, data.scale), maxScale);
        transform.localScale = new Vector3(baseScale.x * scale, baseScale.y, baseScale.z * scale);
        _travel = new Vector2(
            Mathf.Max(0f, laneSize.x * 0.5f - radius * transform.localScale.x),
            Mathf.Max(0f, laneSize.y * 0.5f - radius * transform.localScale.z));

        float requestedAmplitude = Mathf.Max(0f, index == 0 ? data.amplitudes.x : data.amplitudes.y);
        float availableAmplitude = _motion switch
        {
            TargetMotion.Vertical or TargetMotion.DoubleAxis => _travel.y,
            TargetMotion.Circle => Mathf.Min(_travel.x, _travel.y),
            _ => 0f
        };
        // Reduce both paths proportionally on small walls to preserve their different amplitudes.
        float largestAmplitude = Mathf.Max(data.amplitudes.x, data.amplitudes.y);
        _amplitude = largestAmplitude > 0f
            ? requestedAmplitude * Mathf.Min(1f, availableAmplitude / largestAmplitude)
            : 0f;

        PlaceAt(position);
        UpdatePosition(0f);
        SetHighlighted(false);
        SetVisible(!data.IsTimed);
        gameObject.SetActive(true);
    }

    public void PlaceAt(Vector2 position)
    {
        float horizontalRoom = _motion == TargetMotion.Circle ? _travel.x - _amplitude : _travel.x;
        _origin = _center + new Vector3(
            Mathf.Clamp(position.x, -1f, 1f) * horizontalRoom, 0f,
            Mathf.Clamp(position.y, -1f, 1f) * (_travel.y - _amplitude));
        transform.localPosition = _origin;
    }

    public void Relocate(bool avoidPrevious)
    {
        Vector3 previous = transform.localPosition;
        float minimumDistance = Mathf.Min(0.35f, Mathf.Max(_travel.x, _travel.y));
        for (int i = 0; i < 8; i++)
        {
            PlaceAt(new Vector2(Random.Range(-1f, 1f), Random.Range(-1f, 1f)));
            if (!avoidPrevious || (transform.localPosition - previous).sqrMagnitude >= minimumDistance * minimumDistance)
                return;
        }

        // The opposite corner gives a valid distant point even after several close random draws.
        PlaceAt(new Vector2(previous.x < _center.x ? 1f : -1f, previous.z < _center.z ? 1f : -1f));
    }

    public void Deactivate()
    {
        SetHighlighted(false);
        SetVisible(false);
        ClearMarks();
        gameObject.SetActive(false);
    }

    private void Update()
    {
        if (!_timed || _isVisible) UpdatePosition((float)(MotionTime - _startTime));
    }

    private void UpdatePosition(float elapsed)
    {
        switch (_motion)
        {
            case TargetMotion.Horizontal:
            case TargetMotion.DoubleAxis:
                float halfWidth = _travel.x;
                float x = _center.x;
                if (halfWidth > 0f)
                    x += Mathf.PingPong(elapsed * _speed + halfWidth, 2f * halfWidth) - halfWidth;
                float z = _origin.z;
                if (_motion == TargetMotion.DoubleAxis)
                    z += Mathf.Sin(elapsed * _verticalRate + _phase) * _amplitude;
                transform.localPosition = new Vector3(x, _origin.y, z);
                break;

            case TargetMotion.Vertical:
                transform.localPosition = _origin + Vector3.forward * (Mathf.Sin(elapsed * _speed + _phase) * _amplitude);
                break;

            case TargetMotion.Circle:
                float angle = elapsed * _speed + _phase;
                transform.localPosition = _origin + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * _amplitude;
                break;
        }
    }

    public void TakeDamage(int damage, Vector3 hitPoint)
    {
        if (!_isVisible || !isActiveAndEnabled) return;

        Vector3 localHit = transform.InverseTransformPoint(hitPoint);
        float distance = new Vector2(localHit.x, localHit.z).magnitude;
        if (distance > OuterRadius + 0.00001f) return;

        int points = Scores[^1];
        for (int i = 0; i < radii.Length; i++)
        {
            if (distance > radii[i]) continue;
            points = Scores[i];
            break;
        }

        if (SessionManager.Instance == null || !SessionManager.Instance.RegisterHit(this, points)) return;

        float face = localHit.y >= 0f ? 1f : -1f;
        localHit.y = face * 1.03f;
        var pool = TargetPool.Instance;
        if (pool == null) return;

        // Separate the flattened marker from the face while keeping its contact coordinates.
        var mark = pool.GetHitMark(transform.TransformPoint(localHit) + transform.up * (face * 0.001f), transform);
        if (mark == null) return;
        _activeMarks.Add(mark);
        const int trainingMarkLimit = 20;
        if (SessionManager.Instance.IsTraining && _activeMarks.Count > trainingMarkLimit)
        {
            pool.ReturnHitMark(_activeMarks[0]);
            _activeMarks.RemoveAt(0);
        }
    }

    public void SetVisible(bool state)
    {
        _isVisible = state;
        if (state && _timed)
        {
            _startTime = MotionTime;
            UpdatePosition(0f);
        }
        if (countdownCanvas != null) countdownCanvas.gameObject.SetActive(state && _timed);
        if (_collider != null) _collider.enabled = state;
        foreach (var renderer in _renderers) renderer.enabled = state;
        foreach (var mark in _activeMarks)
            if (mark != null) mark.SetActive(state);
    }

    public void SetCountdown(float remaining)
    {
        if (countdownFill == null) return;
        float fraction = Mathf.Clamp01(remaining);
        countdownFill.rectTransform.anchorMax = new Vector2(fraction, 1f);
        countdownFill.color = Color.Lerp(countdownWarning, countdownColor, Mathf.InverseLerp(.15f, .33f, fraction));
    }

    public void SetHighlighted(bool state)
    {
        if (_indicator == null && state && ringMaterial != null)
        {
            const int segments = 64;
            var indicatorObject = new GameObject("Active target outline");
            indicatorObject.transform.SetParent(transform, false);
            _indicator = indicatorObject.AddComponent<LineRenderer>();
            _indicator.useWorldSpace = false;
            _indicator.loop = true;
            _indicator.positionCount = segments;
            _indicator.sharedMaterial = ringMaterial;
            _indicator.shadowCastingMode = ShadowCastingMode.Off;
            _indicator.receiveShadows = false;
            var color = new MaterialPropertyBlock();
            color.SetColor("_BaseColor", new Color(0.10f, 0.95f, 1f));
            _indicator.SetPropertyBlock(color);
            for (int i = 0; i < segments; i++)
            {
                float angle = 2f * Mathf.PI * i / segments;
                _indicator.SetPosition(i, new Vector3(Mathf.Cos(angle) * IndicatorRadius,
                    1.03f, Mathf.Sin(angle) * IndicatorRadius));
            }
        }

        if (_indicator == null) return;
        _indicator.widthMultiplier = Mathf.Min(transform.lossyScale.x, transform.lossyScale.z) * 0.035f;
        _indicator.enabled = state;
    }

    private void ClearMarks()
    {
        foreach (var mark in _activeMarks)
            TargetPool.Instance?.ReturnHitMark(mark);
        _activeMarks.Clear();
    }
}
