using System.Collections.Generic;
using UnityEngine;

namespace Megabonk.BonkWithFriends.MonoBehaviours.Enemies;

internal struct BossOrbSnapshot
{
    public double Timestamp;
    public Vector3 Position;
}

internal class BossOrbInterpolator : MonoBehaviour
{
    private GameObject _gameObject;
    private readonly List<BossOrbSnapshot> _snapshotsBuffer = new();

    private const float InterpolationDelayMs = 0.05f;
    private const int MaxBufferSize = 200;
    private int _lastUsedSnapshotIndex = 0;

    private void Update()
    {
        if (!HasEnoughSnapshots())
            return;

        double renderTime = Time.timeAsDouble - InterpolationDelayMs;
        PerformInterpolation(renderTime);
        CleanupOldSnapshots(renderTime);
    }

    public void Initialize(GameObject go)
    {
        _gameObject = go;
    }

    public void AddSnapshot(BossOrbSnapshot snapshot)
    {
        _snapshotsBuffer.Add(snapshot);

        if (_snapshotsBuffer.Count > MaxBufferSize)
        {
            _snapshotsBuffer.RemoveAt(0);
            _lastUsedSnapshotIndex = Mathf.Max(0, _lastUsedSnapshotIndex - 1);
        }
    }

    private bool HasEnoughSnapshots()
    {
        return _snapshotsBuffer.Count >= 2;
    }

    private void PerformInterpolation(double renderTime)
    {
        if (!FindSnapshotPair(renderTime, out BossOrbSnapshot older, out BossOrbSnapshot newer))
            return;

        float t = CalculateInterpolationFactor(renderTime, older.Timestamp, newer.Timestamp);
        t = Mathf.Clamp01(t);

        if (_gameObject == null || _gameObject.transform == null)
            return;

        _gameObject.transform.position = Vector3.Lerp(older.Position, newer.Position, t);
    }

    private bool FindSnapshotPair(double renderTime, out BossOrbSnapshot older, out BossOrbSnapshot newer)
    {
        older = default;
        newer = default;

        int startIndex = Mathf.Max(0, _lastUsedSnapshotIndex);

        for (int i = startIndex; i < _snapshotsBuffer.Count - 1; i++)
        {
            if (_snapshotsBuffer[i].Timestamp <= renderTime &&
                _snapshotsBuffer[i + 1].Timestamp >= renderTime)
            {
                older = _snapshotsBuffer[i];
                newer = _snapshotsBuffer[i + 1];
                _lastUsedSnapshotIndex = i;
                return true;
            }
        }

        // No newer data, so extrapolate from the last two.
        if (_snapshotsBuffer.Count >= 2)
        {
            older = _snapshotsBuffer[_snapshotsBuffer.Count - 2];
            newer = _snapshotsBuffer[_snapshotsBuffer.Count - 1];
            _lastUsedSnapshotIndex = _snapshotsBuffer.Count - 2;
            return true;
        }

        return false;
    }

    private float CalculateInterpolationFactor(double renderTime, double olderTime, double newerTime)
    {
        return (float)((renderTime - olderTime) / (newerTime - olderTime));
    }

    private void CleanupOldSnapshots(double renderTime)
    {
        int removeCount = 0;
        double threshold = renderTime - InterpolationDelayMs;

        for (int i = 0; i < _snapshotsBuffer.Count - 2; i++)
        {
            if (_snapshotsBuffer[i].Timestamp < threshold)
                removeCount++;
            else
                break;
        }

        if (removeCount > 0)
        {
            _snapshotsBuffer.RemoveRange(0, removeCount);
            _lastUsedSnapshotIndex = Mathf.Max(0, _lastUsedSnapshotIndex - removeCount);
        }
    }
}
