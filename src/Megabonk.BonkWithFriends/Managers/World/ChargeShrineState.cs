using System.Collections.Generic;

namespace Megabonk.BonkWithFriends.Managers.World
{
    // Who is charging which shrine. Host only. Several players can charge the same one.
    public static class ChargeShrineState
    {
        private static readonly Dictionary<int, HashSet<ulong>> _shrineChargers = new(16);

        // Returns true for the first charger, which starts the shrine.
        public static bool AddCharger(int shrineObjectId, ulong playerSteamId)
        {
            if (!_shrineChargers.TryGetValue(shrineObjectId, out var chargers))
            {
                chargers = new HashSet<ulong>();
                _shrineChargers[shrineObjectId] = chargers;
            }

            bool wasEmpty = chargers.Count == 0;
            chargers.Add(playerSteamId);
            return wasEmpty;
        }

        // Returns true if nobody is left, which stops the shrine.
        public static bool RemoveCharger(int shrineObjectId, ulong playerSteamId)
        {
            if (!_shrineChargers.TryGetValue(shrineObjectId, out var chargers))
                return false;

            if (!chargers.Remove(playerSteamId))
                return false;
            if (chargers.Count != 0)
                return false;

            _shrineChargers.Remove(shrineObjectId);
            return true;
        }

        public static List<int> GetShrinesChargedBy(ulong playerSteamId)
        {
            var shrineIds = new List<int>();
            foreach (var pair in _shrineChargers)
                if (pair.Value.Contains(playerSteamId))
                    shrineIds.Add(pair.Key);
            return shrineIds;
        }

        public static bool HasChargers(int shrineObjectId)
        {
            return _shrineChargers.TryGetValue(shrineObjectId, out var c) && c.Count > 0;
        }

        public static int GetChargerCount(int shrineObjectId)
        {
            return _shrineChargers.TryGetValue(shrineObjectId, out var c) ? c.Count : 0;
        }

        // Extra charge speed per additional player.
        private const float SpeedPerExtraCharger = 0.25f;

        // Vanilla's charge time per shrine, saved each time charging starts.
        private static readonly Dictionary<int, float> _baseChargeTimes = new(16);

        public static void ApplyChargeSpeed(int shrineObjectId, ChargeShrine shrine)
        {
            if (!shrine || shrine.completed) return;

            int count = GetChargerCount(shrineObjectId);
            if (!_baseChargeTimes.TryGetValue(shrineObjectId, out float baseTime))
            {
                // Charging just started, so currentChargeTime is still vanilla's.
                if (!shrine.charging || count == 0) return;
                baseTime = shrine.currentChargeTime;
                if (baseTime <= 0f) return;
                _baseChargeTimes[shrineObjectId] = baseTime;
            }

            if (count == 0)
            {
                // Nobody left. Put vanilla's time back so it drains at the normal speed.
                shrine.currentChargeTime = baseTime;
                _baseChargeTimes.Remove(shrineObjectId);
                return;
            }

            shrine.currentChargeTime = baseTime / (1f + (count - 1) * SpeedPerExtraCharger);
        }

        public static void ApplyChargeSpeed(int shrineObjectId)
        {
            var go = MatchContext.Current?.SpawnedObjects.GetObject(shrineObjectId);
            if (go) ApplyChargeSpeed(shrineObjectId, go.GetComponent<ChargeShrine>());
        }

        public static void ClearState()
        {
            _shrineChargers.Clear();
            _baseChargeTimes.Clear();
        }
    }
}
