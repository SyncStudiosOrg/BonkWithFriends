using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers;

// The camera the player is looking through. Camera.main searches by tag, which is too slow for code
// that runs every frame, so cache it and check again on a timer. A new camera is picked up within
// that interval.
internal static class ObserverCamera
{
    private const float RevalidateInterval = 1f;

    private static Camera _cached;
    private static float _nextResolveTime;

    // Null if there's no main camera.
    internal static Camera Resolve()
    {
        float now = Time.unscaledTime;
        if (now < _nextResolveTime)
            return _cached;

        _cached = Camera.main;
        _nextResolveTime = now + RevalidateInterval;
        return _cached;
    }

    internal static void Reset()
    {
        _cached = null;
        _nextResolveTime = 0f;
    }
}
