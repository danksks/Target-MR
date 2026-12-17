using TMPro;
using UnityEngine;

[RequireComponent(typeof(TextMeshPro))]
public class FloatingScore : MonoBehaviour
{
    [SerializeField, Min(.01f)] private float lifetime = 1f;
    [SerializeField] private float rise = .075f;

    private TMP_Text _label;
    private SessionManager _session;
    private double _startedAt;
    private Vector3 _origin;

    public void Show(int awardedPoints, float multiplier, SessionManager session)
    {
        _label = GetComponent<TextMeshPro>();
        string combo = multiplier >= 2f ? "×2" : multiplier >= 1.5f ? "×1.5" : "";
        _label.text = combo.Length == 0 ? $"+{awardedPoints}" : $"+{awardedPoints}  <size=70%>{combo}</size>";
        _session = session;
        _startedAt = session.GameTime;
        _origin = transform.position;
        Update();
    }

    private void Update()
    {
        if (_session == null) return;

        float t = Mathf.Clamp01((float)((_session.GameTime - _startedAt) / lifetime));
        if (t >= 1f)
        {
            Destroy(gameObject);
            return;
        }

        transform.position = _origin + Vector3.up * (rise * t);
        _label.alpha = 1f - t;
        if (Camera.main is { } view)
            transform.rotation = view.transform.rotation;
    }
}
