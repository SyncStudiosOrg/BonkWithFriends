using System.Collections.Generic;
using System.Diagnostics;
using Assets.Scripts.Actors.Enemies;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Enemies
{
    public sealed class EnemyRetargetManager : System.IDisposable
    {
        private const float DefaultInterval = 10f;

        // Gives an enemy its own retarget timing, e.g. fast and short range for ghosts, slow and
        // long range for bosses. Kept here by id because enemies are pooled and can't get extra
        // components.
        private struct RetargetProfile
        {
            public float MinInterval;
            public float MaxInterval;
            // Squared. 0 means no limit.
            public float MaxDistanceSq;
            public float NextSwitchTime;
        }

        private float _lastTickTime;
        private double _rotationCredit;
        private readonly List<NetworkedPlayer> _alivePlayers = new(16);
        private readonly List<EnemyRetargetBatchMessage.Entry> _batchScratch = new(64);
        private readonly EnemyRetargetBatchMessage _batchMsg = new();

        private readonly Dictionary<uint, RetargetProfile> _profiles = new();
        private float _nextProfileSwitchTime = float.PositiveInfinity;
        private readonly PriorityQueue<uint, float> _profileQueue = new();
        private readonly List<NetworkedPlayer> _candidateScratch = new(16);
        private readonly List<Enemy> _deathRetargetScratch = new(64);
        private int _initialTargetPoolFrame = -1;

        // maxDistance 0 means no limit.
        internal void RegisterProfile(uint enemyId, float minInterval, float maxInterval, float maxDistance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server || enemyId == 0)
                return;

            var profile = new RetargetProfile
            {
                MinInterval = minInterval,
                MaxInterval = maxInterval,
                MaxDistanceSq = maxDistance * maxDistance,
                NextSwitchTime = Time.unscaledTime + Random.Range(minInterval, maxInterval)
            };
            _profiles[enemyId] = profile;
            _profileQueue.Enqueue(enemyId, profile.NextSwitchTime);
            if (profile.NextSwitchTime < _nextProfileSwitchTime)
                _nextProfileSwitchTime = profile.NextSwitchTime;
        }

        internal void ClearProfile(uint enemyId)
        {
            if (_profiles.Remove(enemyId) && _profiles.Count == 0)
            {
                _nextProfileSwitchTime = float.PositiveInfinity;
                _profileQueue.Clear();
            }
        }

        // Call every frame on the server. Spreads retargeting over the interval. Enemies with a
        // profile have their own queue, and a player's death retargets right away.
        internal void Tick()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            var ctx = Managers.MatchContext.Current;
            if (ctx == null)
                return;

            float now = Time.unscaledTime;
            float interval = Preferences.EnemyRetargetInterval?.Value ?? DefaultInterval;
            float elapsed = Mathf.Clamp(now - _lastTickTime, 0f, 1f / 30f);
            _lastTickTime = now;
            int count = ctx.HostEnemies.ActiveEnemyIds.Count;
            // Drop old credit when it's turned off, and don't let a stall build up a big batch.
            if (interval > 0f && float.IsFinite(interval) && count > 0)
                _rotationCredit = System.Math.Min(System.Math.Min(count, 64),
                    _rotationCredit + count * (double)elapsed / interval);
            else
                _rotationCredit = 0;
            bool globalDue = _rotationCredit >= 1;

            bool profileDue = now >= _nextProfileSwitchTime;
            if (!globalDue && !profileDue)
                return;

            if (!FillTargetablePlayers())
            {
                // Don't rebuild an empty list every frame while waiting for a player.
                if (profileDue)
                    _nextProfileSwitchTime = now + 0.25f;
                return;
            }

            _batchScratch.Clear();

            if (globalDue)
            {
                long deadline = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * 0.0005);
                int visits = (int)_rotationCredit;
                for (int i = 0; i < visits; i++)
                {
                    if (i > 0 && Stopwatch.GetTimestamp() >= deadline) break;
                    _rotationCredit -= 1;
                    var enemy = ctx.HostEnemies.NextRetargetEnemy(out uint id);
                    if (_profiles.ContainsKey(id) || !enemy)
                        continue;
                    RetargetToRandom(enemy);
                }
            }

            if (profileDue)
                TickProfiled(ctx, now);

            FlushBatch();
        }

        private void TickProfiled(Managers.MatchContext ctx, float now)
        {
            if (_profiles.Count == 0)
            {
                _profileQueue.Clear();
                _nextProfileSwitchTime = float.PositiveInfinity;
                return;
            }

            long deadline = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * 0.0005);
            int visits = 0;
            while (_profileQueue.TryPeek(out uint id, out float due) && due <= now && visits < 64)
            {
                if (visits > 0 && Stopwatch.GetTimestamp() >= deadline) break;
                _profileQueue.Dequeue();
                visits++;
                // Old entries from removed or replaced profiles. Skip them.
                if (!_profiles.TryGetValue(id, out var profile) || profile.NextSwitchTime != due)
                    continue;

                var enemy = ctx.HostEnemies.GetTrackedEnemy(id);
                if (!enemy)
                {
                    _profiles.Remove(id);
                    continue;
                }

                RetargetToRandom(enemy, profile.MaxDistanceSq);
                profile.NextSwitchTime = now + Random.Range(profile.MinInterval, profile.MaxInterval);
                _profiles[id] = profile;
                _profileQueue.Enqueue(id, profile.NextSwitchTime);
            }
            _nextProfileSwitchTime = _profileQueue.TryPeek(out _, out float next)
                ? next : float.PositiveInfinity;
        }

        // Moves every enemy off a dead player. Server only, also used for the host's own death.
        internal void RetargetAwayFrom(ulong deadSteamId)
        {
            // Enemies spawned later this frame can't use the list from before the death.
            _initialTargetPoolFrame = -1;
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;
            if (deadSteamId == 0)
                return;

            var ctx = Managers.MatchContext.Current;
            if (ctx == null)
                return;
            // AlivePlayerPool skips dead players, so deadSteamId can't be picked again.
            if (!FillTargetablePlayers())
                return;

            _batchScratch.Clear();
            var targeting = _deathRetargetScratch;
            targeting.Clear();
            ctx.HostEnemies.CollectEnemiesTargeting(deadSteamId, targeting);
            // Ignore range here, the old target is dead.
            for (int i = 0; i < targeting.Count; i++)
                RetargetToRandom(targeting[i]);
            // Don't keep dead enemies alive through this list.
            targeting.Clear();

            FlushBatch();
        }

        // Pick the first target before the spawn message is built, so it goes out with the spawn
        // and doesn't need its own message.
        internal ulong AssignInitialTarget(Enemy enemy)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return 0;
            if (enemy == null || enemy.id == 0)
                return 0;

            var ctx = Managers.MatchContext.Current;
            if (ctx == null)
                return 0;
            if (ctx.HostEnemies.GetTrackedEnemy(enemy.id) == null)
                return 0;
            int frame = Time.frameCount;
            if (_initialTargetPoolFrame != frame)
            {
                FillTargetablePlayers();
                _initialTargetPoolFrame = frame;
            }
            if (_alivePlayers.Count == 0)
                return 0;

            return RetargetToNearest(enemy);
        }

        private ulong RetargetToNearest(Enemy enemy)
        {
            Vector3 enemyPosition = enemy.transform.position;
            NetworkedPlayer nearest = null;
            float nearestDistanceSq = float.MaxValue;

            foreach (var player in _alivePlayers)
            {
                if (!player)
                    continue;

                var playerTransform = player.transform;
                if (!playerTransform)
                    continue;

                float distanceSq = (playerTransform.position - enemyPosition).sqrMagnitude;
                if (distanceSq >= nearestDistanceSq)
                    continue;

                nearest = player;
                nearestDistanceSq = distanceSq;
            }

            return nearest ? ApplyTarget(enemy, nearest, queueMessage: false) : 0;
        }

        private bool FillTargetablePlayers()
        {
            AlivePlayerPool.Fill(_alivePlayers);
            for (int i = _alivePlayers.Count - 1; i >= 0; i--)
            {
                var player = _alivePlayers[i];
                if (!player || !player.CachedRigidbody)
                    _alivePlayers.RemoveAt(i);
            }

            return _alivePlayers.Count != 0;
        }

        private ulong RetargetToRandom(Enemy enemy, float maxDistanceSq = 0f, bool queueMessage = true)
        {
            var pool = _alivePlayers;

            if (maxDistanceSq > 0f)
            {
                Vector3 enemyPos = enemy.transform.position;
                _candidateScratch.Clear();

                foreach (var player in _alivePlayers)
                {
                    if (player == null)
                        continue;
                    if ((player.transform.position - enemyPos).sqrMagnitude <= maxDistanceSq)
                        _candidateScratch.Add(player);
                }

                // Nobody in range, so keep the current target. A ghost shouldn't cross the map.
                // Checked again next time.
                if (_candidateScratch.Count == 0)
                    return 0;

                pool = _candidateScratch;
            }

            var target = pool[Random.Range(0, pool.Count)];
            return ApplyTarget(enemy, target, queueMessage);
        }

        private ulong ApplyTarget(Enemy enemy, NetworkedPlayer target, bool queueMessage)
        {
            // The player may have lost their body since. Never send a target the enemy can't walk
            // to.
            if (!target)
                return 0;

            var rigidbody = target.CachedRigidbody;
            if (!rigidbody)
                return 0;

            ulong previousTargetSteamId = EnemyTargetTracker.GetTarget(enemy.id);
            enemy.target = rigidbody;
            EnemyTargetTracker.SetTarget(enemy.id, target.SteamId);
            if (queueMessage && target.SteamId != previousTargetSteamId)
                _batchScratch.Add(new EnemyRetargetBatchMessage.Entry
                {
                    EnemyId = enemy.id,
                    TargetSteamId = target.SteamId
                });
            return target.SteamId;
        }

        private void FlushBatch()
        {
            if (_batchScratch.Count == 0)
                return;
            _batchMsg.Entries.Clear();
            _batchMsg.SessionId = EnemyMessageStamp.SessionId;
            _batchMsg.RoundId = EnemyMessageStamp.RoundId;
            foreach (var e in _batchScratch)
                _batchMsg.Entries.Add(e);
            SteamNetworkServer.Instance?.BroadcastMessage(_batchMsg);
        }

        internal void Reset()
        {
            _lastTickTime = 0f;
            _rotationCredit = 0;
            _alivePlayers.Clear();
            _batchScratch.Clear();
            _batchMsg.Entries.Clear();
            _profiles.Clear();
            _nextProfileSwitchTime = float.PositiveInfinity;
            _profileQueue.Clear();
            _candidateScratch.Clear();
            _initialTargetPoolFrame = -1;
        }

        public void Dispose() => Reset();
    }
}
