using System.Collections.Generic;
using UnityEngine;

public class TargetPool : MonoBehaviour
{
    public static TargetPool Instance { get; private set; }

    [SerializeField] private Target targetPrefab;
    [SerializeField] private GameObject hitMarkPrefab;
    [SerializeField] private int initialTargets = 6;
    [SerializeField] private int initialMarks = 30;

    private readonly List<Target> _targets = new();
    private readonly Queue<GameObject> _marks = new();
    private Vector3 _baseTargetScale;

    private void Awake()
    {
        Instance = this;
        _baseTargetScale = targetPrefab.transform.localScale;

        for (int i = 0; i < initialTargets; i++)
        {
            var t = Instantiate(targetPrefab, transform);
            t.gameObject.SetActive(false);
            _targets.Add(t);
        }

        for (int i = 0; i < initialMarks; i++)
        {
            var m = Instantiate(hitMarkPrefab, transform);
            m.SetActive(false);
            _marks.Enqueue(m);
        }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public Vector2 GetTargetFootprint(float scale, bool highlight) =>
        Target.GetFootprint(_baseTargetScale, scale, highlight);

    public Target SpawnTarget(Transform parent, float laneCenter, Vector2 laneSize, Vector2 position,
        LevelData data, int index, bool reserveHighlight)
    {
        _targets.RemoveAll(t => t == null);
        Target target = _targets.Find(t => !t.gameObject.activeSelf);
        if (target == null)
        {
            target = Instantiate(targetPrefab, transform);
            _targets.Add(target);
        }

        target.transform.SetParent(parent, false);
        target.transform.localRotation = Quaternion.identity;
        target.Activate(laneCenter, laneSize, position, data, index, reserveHighlight, _baseTargetScale);
        return target;
    }

    public void ReturnAllTargets()
    {
        foreach (var t in _targets)
        {
            if (t != null && t.gameObject.activeSelf)
            {
                t.Deactivate();
                // The pool hierarchy can be deactivating when the session is disabled.
                if (gameObject.activeInHierarchy) t.transform.SetParent(transform, false);
            }
        }
    }

    public GameObject GetHitMark(Vector3 pos, Transform target)
    {
        if (hitMarkPrefab == null) return null;
        GameObject mark = null;
        while (_marks.Count > 0 && mark == null)
            mark = _marks.Dequeue();
        if (mark == null) mark = Instantiate(hitMarkPrefab);
        // Align with the target's axes and compensate its scale from the authored size.
        var size = hitMarkPrefab.transform.localScale;
        var targetScale = target.lossyScale;
        var markTransform = mark.transform;
        markTransform.SetParent(target, false);
        markTransform.localRotation = Quaternion.identity;
        markTransform.localScale = new Vector3(size.x / targetScale.x, size.y / targetScale.y, size.z / targetScale.z);
        markTransform.position = pos;
        mark.SetActive(true);
        return mark;
    }

    public void ReturnHitMark(GameObject mark)
    {
        if (mark == null) return;
        mark.SetActive(false);
        if (gameObject.activeInHierarchy) mark.transform.SetParent(transform, false);
        mark.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        mark.transform.localScale = hitMarkPrefab.transform.localScale;
        _marks.Enqueue(mark);
    }
}
