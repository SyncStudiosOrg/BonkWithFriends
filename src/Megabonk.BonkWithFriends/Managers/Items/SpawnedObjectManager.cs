using System;
using System.Collections;
using System.Collections.Generic;

using Assets.Scripts.Game.MapGeneration;
using Assets.Scripts.Inventory__Items__Pickups.Chests;
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using Assets.Scripts.Inventory__Items__Pickups.Items;
using Assets.Scripts.Managers;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Megabonk.BonkWithFriends.Managers.World
{
    public partial class SpawnedObjectManager : IDisposable
    {
        #region Network Flags

        // Replays can trigger other replays, so count the depth. Broadcasts stay off until the
        // outermost one is done.
        private int _networkSuppressionDepth;
        public bool CanSendNetworkMessages => _networkSuppressionDepth == 0;

        public IDisposable SuppressNetworkMessages()
        {
            _networkSuppressionDepth++;
            return new NetworkSuppressionScope(this);
        }

        private sealed class NetworkSuppressionScope : IDisposable
        {
            private SpawnedObjectManager _owner;

            internal NetworkSuppressionScope(SpawnedObjectManager owner) => _owner = owner;

            public void Dispose()
            {
                if (_owner == null) return;
                _owner._networkSuppressionDepth--;
                _owner = null;
            }
        }

        #endregion

        #region Object Registry

        private readonly Dictionary<int, GameObject> _idToObject = new Dictionary<int, GameObject>(256);
        // Keyed by pointer. Il2CppInterop can hand out several wrappers for one object and they
        // don't compare equal, so a GameObject key misses. The entry holds the wrapper, which keeps
        // the address from being reused while it's in here.
        private readonly Dictionary<IntPtr, (GameObject Object, int Id)> _objectToId = new(256);
        private int _nextObjectId = 0;

        // Added to a boss spawner's id to get its portal's id. Both sides can work it out without a
        // message.
        private const int BossPortalIdFlag = 1 << 30;

        internal static int BossPortalId(int bossSpawnerId) => bossSpawnerId | BossPortalIdFlag;

        // Fixed ids for the final boss teleport and the win portal, the same on every peer. Bit 29
        // is above the normal ids and doesn't overlap BossPortalIdFlag (bit 30).
        internal const int FinalBossSpawnerReservedId = (1 << 29) | 1;
        internal const int FinalPortalReservedId = (1 << 29) | 2;

        // The host decides portal state. Handlers run on the main thread, so the first HashSet.Add
        // wins if two clients ask at once.
        private readonly Dictionary<int, InteractableBossSpawner> _bossSpawnerByPortalId = new();
        // Every spawner hears about every released enemy. A pointer lookup beats checking all
        // portals with Unity's !=.
        private readonly Dictionary<IntPtr, int> _bossPortalIdBySpawnerPtr = new();
        private readonly HashSet<int> _activatedBossPortalIds = new();
        private readonly HashSet<int> _unlockedBossPortalIds = new();
        private readonly HashSet<int> _consumedPortalIds = new();
        private Coroutine _portalTransitionRecovery;
        private bool _stageTransitionCommitted;
        internal bool IsStageTransitionCommitted => _stageTransitionCommitted;
        private bool _disposed;

        public T GetSpecific<T>() where T : MonoBehaviour
        {
            foreach (var kvp in _idToObject)
            {
                if (kvp.Value == null) continue;

                var component = kvp.Value.GetComponent<T>();
                if (component != null)
                    return component;
            }
            return null;
        }

        #endregion

        #region Spawn Queue

        private struct PendingSpawn
        {
            public int Id;
            public string PrefabName;
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Scale;
            public int SubType;  // rarity (ShadyGuy/Microwave)
        }

        private readonly List<PendingSpawn> _pendingSpawns = new List<PendingSpawn>(128);

        #endregion

        #region Client Spawn Queue (deferred until prefabs registered)

        private bool _prefabsRegistered = false;

        // Last round whose full world snapshot we've applied. Clients wait for this before they
        // report ready.
        private int _appliedSnapshotSyncId = 0;

        // Client: do we have the host's full world for this round?
        public bool HasAppliedSnapshot(int syncId) => syncId > 0 && _appliedSnapshotSyncId >= syncId;

        // Host: is this floor done generating? Snapshot requests that come in earlier wait until it
        // is.
        private bool _worldGenerationComplete = false;
        private readonly List<CSteamID> _pendingSnapshotRequests = new List<CSteamID>(4);

        private readonly List<SpawnedObjectBatchMessage> _deferredBatches = new List<SpawnedObjectBatchMessage>(4);

        public bool ArePrefabsRegistered() => _prefabsRegistered;

        // Also processes the spawn batches that came in too early.
        public void OnPrefabRegistrationComplete()
        {
            ModLogger.Msg($"[SpawnedObjectManager] Prefab registration complete, processing {_deferredBatches.Count} deferred batches");

            foreach (var batch in _deferredBatches)
            {
                ProcessSpawnedObjectBatch(batch);
            }
            _deferredBatches.Clear();
            _prefabsRegistered = true;
        }

        #endregion

        #region Prefab Registry

        private readonly Dictionary<string, GameObject> _prefabRegistry = new Dictionary<string, GameObject>(128);

        public void AddPrefab(GameObject prefab)
        {
            if (prefab == null) return;

            if (_prefabRegistry.TryAdd(prefab.name, prefab))
            {
                ModLogger.Msg($"[SpawnedObjectManager] Registered prefab: {prefab.name}");
            }
        }

        private GameObject GetPrefabFromRegistry(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return null;

            if (_prefabRegistry.TryGetValue(prefabName, out var prefab))
            {
                return prefab;
            }

            return null;
        }

        private void ClearPrefabRegistry()
        {
            _prefabRegistry.Clear();
            ModLogger.Msg("[SpawnedObjectManager] Prefab registry cleared");
        }

        #endregion

        #region Prefab Cache

        private SpawnInteractables _spawnerCache;
        private RandomObjectPlacer _randomPlacerCache;

        private SpawnInteractables GetSpawner()
        {
            if (_spawnerCache == null)
            {
                _spawnerCache = Object.FindObjectOfType<SpawnInteractables>();
            }
            return _spawnerCache;
        }

        private RandomObjectPlacer GetRandomPlacer()
        {
            if (_randomPlacerCache == null)
            {
                _randomPlacerCache = Object.FindObjectOfType<RandomObjectPlacer>();
            }
            return _randomPlacerCache;
        }

        #endregion

        #region Registration

        public void RegisterHostObject(
            GameObject go,
            string prefabName,
            Vector3 position,
            Quaternion rotation,
            int subType = 0)
        {
            if (!go) return;

            if (_objectToId.ContainsKey(go.Pointer))
            {
                ModLogger.Warning($"[SpawnedObjectManager] Object {go.name} already registered");
                return;
            }

            int id = _nextObjectId++;
            _idToObject[id] = go;
            _objectToId[go.Pointer] = (go, id);

            subType = GetSpawnSubType(go, subType);
            _pendingSpawns.Add(new PendingSpawn
            {
                Id = id,
                PrefabName = prefabName,
                Position = position,
                Rotation = rotation,
                Scale = go.transform.localScale,
                SubType = subType
            });

            ModLogger.Msg($"[SpawnedObjectManager] Registered {prefabName} (SubType: {subType}) with ID {id}");

            RegisterBossPortalFor(go, id);
        }

        // Host: for objects spawned mid-match (tumbleweeds, for example). Sends them right away in
        // a batch of one. BroadcastPendingSpawns would send the whole list again.
        public void RegisterHostObjectAndBroadcast(
            GameObject go,
            string prefabName,
            Vector3 position,
            Quaternion rotation,
            int subType = 0)
        {
            if (!go) return;
            if (_objectToId.ContainsKey(go.Pointer)) return;

            RegisterHostObject(go, prefabName, position, rotation, subType);

            if (!TryGetObjectId(go, out int id))
                return;

            subType = GetSpawnSubType(go, subType);
            var msg = new SpawnedObjectBatchMessage();
            msg.Spawns.Add(new SpawnedObjectData
            {
                Id = id,
                PrefabName = prefabName,
                Position = position,
                Rotation = rotation,
                Scale = go.transform.localScale,
                SubType = subType
            });

            SteamNetworkServer.Instance?.BroadcastMessage(msg);
        }

        private static int GetSpawnSubType(GameObject go, int fallback)
        {
            // Each peer rolls goldChance on its own in Awake, so send the result: 0 none, 1 normal,
            // 2 golden.
            var shrine = go.GetComponentInChildren<ChargeShrine>(true);
            return shrine ? (shrine.isGolden ? 2 : 1) : fallback;
        }

        // For objects where both sides work out the same id, like crypt pots. Nothing is broadcast
        // and _nextObjectId doesn't change.
        public void RegisterSharedObject(int id, GameObject go)
        {
            if (!go) return;

            if (_idToObject.ContainsKey(id))
            {
                _objectToId[go.Pointer] = (go, id);
                return;
            }

            _idToObject[id] = go;
            _objectToId[go.Pointer] = (go, id);
        }

        // Registers the final boss teleport or win portal, either from the Start /
        // GetInteractString postfixes or with the host's id. Does nothing if it's already
        // registered. On tile maps nothing else registers these.
        internal void EnsureFinalInteractableRegistered(GameObject go, int id)
        {
            if (!go || _objectToId.ContainsKey(go.Pointer))
                return;

            if (_idToObject.TryGetValue(id, out var existing) && existing)
                return;

            _idToObject[id] = go;
            _objectToId[go.Pointer] = (go, id);
            ModLogger.Msg($"[SpawnedObjectManager] Registered final interactable {go.name} under id {id}");
        }

        public void DespawnHostObject(GameObject go)
        {
            if (!TryGetObjectId(go, out int id))
                return;

            SteamNetworkServer.Instance?.BroadcastMessage(new SpawnedObjectDespawnedMessage { ObjectId = id });
            UnregisterObject(id);
        }

        internal void HandleObjectDespawned(SpawnedObjectDespawnedMessage msg)
        {
            var go = GetObject(msg.ObjectId);
            UnregisterObject(msg.ObjectId);

            if (go)
                Object.Destroy(go);
        }

        // Also registers a boss spawner's portal. The portal isn't a prefab and is never in
        // SpawnedObjectBatch, so its id comes from the spawner's. Does nothing for other objects.
        private void RegisterBossPortalFor(GameObject go, int objectId)
        {
            var bossSpawner = go.GetComponentInChildren<InteractableBossSpawner>(true);
            if (bossSpawner == null) return;

            var portalGo = bossSpawner.portal;
            if (portalGo == null)
            {
                ModLogger.Warning($"[SpawnedObjectManager] Boss spawner {objectId} has no portal reference");
                return;
            }

            if (portalGo.GetComponent<InteractablePortal>() == null)
            {
                ModLogger.Warning($"[SpawnedObjectManager] Boss spawner {objectId} portal has no InteractablePortal component");
                return;
            }

            RegisterBossPortal(objectId, portalGo, bossSpawner);
        }

        // Safe to call twice. Doesn't broadcast and doesn't use up an id.
        private void RegisterBossPortal(int bossSpawnerId, GameObject portalGo,
            InteractableBossSpawner bossSpawner)
        {
            int portalId = BossPortalId(bossSpawnerId);

            _bossSpawnerByPortalId[portalId] = bossSpawner;
            _bossPortalIdBySpawnerPtr[bossSpawner.Pointer] = portalId;

            if (_idToObject.ContainsKey(portalId))
            {
                _objectToId[portalGo.Pointer] = (portalGo, portalId);
                portalGo.SetActive(_unlockedBossPortalIds.Contains(portalId));
                return;
            }

            _idToObject[portalId] = portalGo;
            _objectToId[portalGo.Pointer] = (portalGo, portalId);

            // Some prefabs start with the portal open. Keep it closed until the host sees the boss
            // spawn and die. The host's unlock may already have arrived.
            portalGo.SetActive(_unlockedBossPortalIds.Contains(portalId));

            ModLogger.Msg($"[SpawnedObjectManager] Registered boss portal for spawner {bossSpawnerId} with ID {portalId}");
        }

        // Host: this spawner's boss fight has started. Before that, an empty boss list just means
        // nothing has spawned yet.
        internal void MarkBossSpawnerActivated(InteractableBossSpawner bossSpawner)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server || bossSpawner == null)
                return;

            if (!_bossPortalIdBySpawnerPtr.TryGetValue(bossSpawner.Pointer, out int portalId))
            {
                ModLogger.Warning("[SpawnedObjectManager] Activated boss spawner has no registered portal");
                return;
            }

            _activatedBossPortalIds.Add(portalId);
            if (bossSpawner.portal != null)
                bossSpawner.portal.SetActive(false);

            ModLogger.Msg($"[SpawnedObjectManager] Armed boss portal {portalId} for active encounter");
        }

        // Host: only looks at the spawner whose callback just ran, and only if it was activated.
        internal void PublishUnlockedBossPortal(InteractableBossSpawner bossSpawner)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server || bossSpawner == null)
                return;

            if (!_bossPortalIdBySpawnerPtr.TryGetValue(bossSpawner.Pointer, out int portalId) ||
                !_activatedBossPortalIds.Contains(portalId) ||
                _unlockedBossPortalIds.Contains(portalId) ||
                _consumedPortalIds.Contains(portalId) ||
                bossSpawner.portal == null ||
                !bossSpawner.CanSpawnPortal())
            {
                return;
            }

            // Runs for every released enemy, and CanSpawnPortal() only means there is a next stage
            // (IDA). The boss is dead once bossEnemies was filled and is empty again.
            var bossEnemies = bossSpawner.bossEnemies;
            if (bossEnemies == null || bossEnemies.Count != 0)
                return;

            UnlockBossPortal(portalId, bossSpawner.portal, broadcast: true);
        }

        // Client: vanilla can toggle the portal from local enemies, so set the host's state again
        // afterwards.
        internal void ApplyClientBossPortalVisibility(InteractableBossSpawner bossSpawner)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client || bossSpawner == null)
                return;

            if (!_bossPortalIdBySpawnerPtr.TryGetValue(bossSpawner.Pointer, out int portalId) ||
                bossSpawner.portal == null)
            {
                return;
            }

            bool visible = _unlockedBossPortalIds.Contains(portalId) &&
                           !_consumedPortalIds.Contains(portalId);
            if (bossSpawner.portal.activeSelf != visible)
                bossSpawner.portal.SetActive(visible);
        }

        private void UnlockBossPortal(int portalId, GameObject portalGo, bool broadcast)
        {
            if (!_unlockedBossPortalIds.Add(portalId))
                return;

            portalGo.SetActive(true);

            if (broadcast && SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                SteamNetworkServer.Instance?.BroadcastMessage(new BossPortalUnlockedMessage
                {
                    PortalObjectId = portalId
                });
            }

            ModLogger.Diag($"[Portal] Boss exit unlocked; portalId={portalId}, role={SteamNetworkManager.Mode}, stageIndex={MapController.index}.");
        }

        internal void HandleBossPortalUnlocked(int portalId)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client ||
                _consumedPortalIds.Contains(portalId))
            {
                return;
            }

            var portalGo = GetObject(portalId);
            if (!portalGo || !_bossSpawnerByPortalId.ContainsKey(portalId))
            {
                // This can arrive before the portal is registered. RegisterBossPortal opens it
                // then.
                _unlockedBossPortalIds.Add(portalId);
                ModLogger.Msg($"[SpawnedObjectManager] Queued unlock for boss portal {portalId}");
                return;
            }

            UnlockBossPortal(portalId, portalGo, broadcast: false);
        }

        internal InteractableBossSpawner GetBossSpawnerForPortal(int portalId) =>
            _bossSpawnerByPortalId.TryGetValue(portalId, out var spawner) ? spawner : null;

        // Clients only ask. The host checks it the same way for everyone and broadcasts if it's
        // allowed.
        public bool RequestPortalUse(GameObject portalGo, ulong playerSteamId)
        {
            GameObject registeredGo = portalGo;
            int portalId = -1;

            // Some interactables (GhostBossLeave) sit below the registered root, so walk up to find
            // the id.
            for (Transform current = portalGo != null ? portalGo.transform : null;
                 current != null && portalId == -1;
                 current = current.parent)
            {
                registeredGo = current.gameObject;
                portalId = GetObjectId(registeredGo);
            }

            var kind = GetPortalKind(registeredGo);
            if (portalId == -1 || kind == PortalKind.None)
                return false;

            var msg = new InteractableUsedMessage
            {
                PlayerSteamId = playerSteamId,
                ObjectId = portalId,
                Kind = kind
            };

            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                SteamNetworkClient.Instance?.SendMessage(msg);
                return true;
            }

            return SteamNetworkManager.Mode == SteamNetworkMode.Server && HandlePortalUseMessage(msg);
        }

        // Server handles a request, client a confirmed use. Returns true for any portal so the
        // normal interaction code skips it. PlayerSystem calls this for every id, so it has to be
        // cheap when it isn't a portal.
        internal bool HandlePortalUseMessage(InteractableUsedMessage msg)
        {
            var portalGo = GetObject(msg.ObjectId);
            if (!portalGo)
                portalGo = ResolveFinalInteractable(msg.Kind, msg.ObjectId);

            if (!portalGo || GetPortalKind(portalGo) == PortalKind.None)
                return false;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                string originalTag = portalGo.tag;
                if (!TryConsumePortal(msg.ObjectId, portalGo))
                    return true;

                var stagePortal = portalGo.GetComponent<InteractablePortal>();
                if (stagePortal != null && _portalTransitionRecovery == null)
                    _portalTransitionRecovery = CoroutineRunner.Start(
                        RecoverStagePortalTransition(msg.ObjectId, stagePortal, MapController.index, originalTag));

                // Goes to everyone, including whoever asked. Clients don't start the transition
                // before this.
                SteamNetworkServer.Instance?.BroadcastMessage(msg);

                if (ShouldReviveOnPortalUse(portalGo))
                    Networking.Handlers.PlayerSystem.ReviveAllAndBroadcast();
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                ApplyPortalCommit(msg.ObjectId, portalGo);
            }

            return true;
        }

        private IEnumerator RecoverStagePortalTransition(int portalId, InteractablePortal portal,
            int stageIndex, string originalTag)
        {
            // Vanilla waits two seconds and then quietly gives up if the host is dead. Run this
            // separately, so a disabled portal can't stop it.
            yield return new WaitForSeconds(3f);
            _portalTransitionRecovery = null;
            if (_disposed || SteamNetworkManager.Mode != SteamNetworkMode.Server ||
                MatchContext.Current?.SpawnedObjects != this ||
                MatchContext.Current.GameState.State != GameLifecycleState.GameStarted ||
                MapController.index != stageIndex)
                yield break;

            ModLogger.Diag($"[Portal] Recovering accepted stage transition; portalId={portalId}, " +
                $"stageIndex={stageIndex}. The vanilla portal did not advance the stage after its delay.");
            try
            {
                // The host's prefix revives everyone and the postfix sends LoadStage, so this works
                // even if the host is dead.
                MapController.LoadNextStage();
            }
            catch (Exception ex)
            {
                // Only retry if the stage didn't change, or we could skip one.
                if (MapController.index == stageIndex)
                {
                    _stageTransitionCommitted = false;
                    _consumedPortalIds.Remove(portalId);
                    if (portal)
                    {
                        portal.done = false;
                        portal.restarted = false;
                        portal.gameObject.tag = originalTag;
                    }
                }
                ModLogger.Error($"[Portal] Stage transition recovery failed; portalId={portalId}, " +
                    $"fromStage={stageIndex}, currentStage={MapController.index}, " +
                    $"retryAllowed={MapController.index == stageIndex}. {ex}");
            }
        }

        // Finds the final boss teleport or win portal by type. The host gives the final boss rig a
        // normal id, so a client that missed its spawn can't find it by id. Returns null for other
        // portals, since there could be several.
        private GameObject ResolveFinalInteractable(PortalKind kind, int objectId)
        {
            GameObject go;

            if (kind == PortalKind.BossSpawnerFinal)
                go = FindSceneInstance<InteractableBossSpawnerFinal>();
            else if (kind == PortalKind.PortalFinal)
                go = FindSceneInstance<InteractablePortalFinal>();
            else
                return null;

            if (!go)
            {
                ModLogger.Warning($"[SpawnedObjectManager] No scene instance found for final interactable {kind} (id {objectId})");
                return null;
            }

            EnsureFinalInteractableRegistered(go, objectId);
            ModLogger.Msg($"[SpawnedObjectManager] Late-resolved final interactable {go.name} ({kind}) for id {objectId}");
            return go;
        }

        private static GameObject FindSceneInstance<T>() where T : Component
        {
            var active = Object.FindObjectOfType<T>();
            if (active)
                return active.gameObject;

            // The final rig can be hidden, and FindObjectOfType skips inactive objects.
            // FindObjectsOfTypeAll finds it but also returns prefabs, so check the scene.
            foreach (var candidate in UnityEngine.Resources.FindObjectsOfTypeAll<T>())
            {
                if (candidate && candidate.gameObject.scene.IsValid())
                    return candidate.gameObject;
            }

            return null;
        }

        private bool TryConsumePortal(int portalId, GameObject portalGo)
        {
            if (_portalTransitionRecovery != null)
            {
                ModLogger.Diag($"[Portal] Use rejected: another accepted transition is pending; portalId={portalId}, stageIndex={MapController.index}.");
                return false;
            }
            if (_consumedPortalIds.Contains(portalId) || !portalGo.activeInHierarchy)
            {
                ModLogger.Diag($"[Portal] Use rejected: consumed or inactive; portalId={portalId}, consumed={_consumedPortalIds.Contains(portalId)}, active={portalGo.activeInHierarchy}.");
                return false;
            }

            var portal = portalGo.GetComponent<InteractablePortal>();
            var finalPortal = portalGo.GetComponent<InteractablePortalFinal>();
            var ghostLeave = portalGo.GetComponentInChildren<InteractableGhostBossLeave>(true);
            var finalBossSpawner = portalGo.GetComponentInChildren<InteractableBossSpawnerFinal>(true);

            if (portal != null)
            {
                if (portal.done)
                {
                    ModLogger.Diag($"[Portal] Use rejected: native portal is already done; portalId={portalId}, stageIndex={MapController.index}.");
                    return false;
                }

                bool isBossPortal = (portalId & BossPortalIdFlag) != 0;
                if (isBossPortal)
                {
                    // Bosses must have spawned and all be dead. CanSpawnPortal doesn't check that.
                    // The unlock already did, but this is the last chance to catch a bad one.
                    if (!_bossSpawnerByPortalId.TryGetValue(portalId, out var spawner) ||
                        spawner == null ||
                        !_activatedBossPortalIds.Contains(portalId) ||
                        !_unlockedBossPortalIds.Contains(portalId) ||
                        spawner.bossEnemies == null ||
                        spawner.bossEnemies.Count != 0 ||
                        !spawner.CanSpawnPortal())
                    {
                        ModLogger.Diag($"[Portal] Use rejected: boss exit is locked; portalId={portalId}, " +
                            $"spawnerReady={spawner != null}, activated={_activatedBossPortalIds.Contains(portalId)}, " +
                            $"unlocked={_unlockedBossPortalIds.Contains(portalId)}, remainingBosses={spawner?.bossEnemies?.Count ?? -1}, " +
                            $"canSpawnPortal={spawner != null && spawner.CanSpawnPortal()}, stageIndex={MapController.index}.");
                        return false;
                    }
                }
            }
            else if (finalPortal != null)
            {
                if (finalPortal.done)
                    return false;
            }
            else if (ghostLeave != null)
            {
                if (ghostLeave.hasInteracted || !ghostLeave.isBossDead || !ghostLeave.CanInteract())
                    return false;
            }
            else if (finalBossSpawner != null)
            {
                // Interact() checks this too, but refuse early so we don't have to undo it.
                if (finalBossSpawner.done)
                    return false;
            }

            // Mark it before calling game code, so a second request in the same frame can't start
            // another transition.
            if (!_consumedPortalIds.Add(portalId))
                return false;

            bool committed;
            bool previousTransition = _stageTransitionCommitted;
            if (portal != null || finalPortal != null || finalBossSpawner != null)
                _stageTransitionCommitted = true;
            string originalTag = portalGo.tag;
            try
            {
                committed = ExecutePortalInteraction(portal, finalPortal, ghostLeave, finalBossSpawner);
            }
            catch (Exception ex)
            {
                _stageTransitionCommitted = previousTransition;
                _consumedPortalIds.Remove(portalId);
                if (portal)
                {
                    portal.StopAllCoroutines();
                    portal.done = false;
                    portal.restarted = false;
                    portalGo.tag = originalTag;
                }
                ModLogger.Error($"[Portal] Portal interaction threw before acceptance; " +
                    $"portalId={portalId}. Stage portal consumption was rolled back. {ex}");
                return false;
            }
            if (!committed)
            {
                _stageTransitionCommitted = previousTransition;
                _consumedPortalIds.Remove(portalId);
                ModLogger.Warning($"[SpawnedObjectManager] Portal {portalId} rejected by game interaction");
                return false;
            }

            ModLogger.Diag($"[Portal] Host accepted portal use; portalId={portalId}, kind={GetPortalKind(portalGo)}, " +
                $"stageIndex={MapController.index}, paused={MyTime.paused}. Publishing commit to clients.");
            return true;
        }

        private void ApplyPortalCommit(int portalId, GameObject portalGo)
        {
            if (!_consumedPortalIds.Add(portalId))
                return;

            portalGo.SetActive(true);

            var portal = portalGo.GetComponent<InteractablePortal>();
            var finalPortal = portalGo.GetComponent<InteractablePortalFinal>();
            var ghostLeave = portalGo.GetComponentInChildren<InteractableGhostBossLeave>(true);
            var finalBossSpawner = portalGo.GetComponentInChildren<InteractableBossSpawnerFinal>(true);

            // Interact() starts a coroutine on the interactable (IDA). On an inactive object Unity
            // only logs a warning, Interact() still returns true, and the teleport never happens.
            // So activate every parent up to the root.
            ActivateChainTo(portalGo,
                (Component)portal ?? (Component)finalPortal ?? (Component)ghostLeave ?? finalBossSpawner);

            if (portal != null || finalPortal != null || finalBossSpawner != null)
                _stageTransitionCommitted = true;
            bool accepted = ExecutePortalInteraction(portal, finalPortal, ghostLeave, finalBossSpawner);
            ModLogger.Diag($"[Portal] Client applied host commit; portalId={portalId}, kind={GetPortalKind(portalGo)}, " +
                $"nativeAccepted={accepted}, stageIndex={MapController.index}, paused={MyTime.paused}.");
        }

        private static void ActivateChainTo(GameObject root, Component component)
        {
            if (component == null || !root)
                return;

            for (Transform current = component.transform;
                 current != null;
                 current = current.parent)
            {
                var go = current.gameObject;
                if (!go.activeSelf)
                    go.SetActive(true);

                if (go == root)
                    return;
            }
        }

        private static bool ExecutePortalInteraction(InteractablePortal portal,
            InteractablePortalFinal finalPortal, InteractableGhostBossLeave ghostLeave,
            InteractableBossSpawnerFinal finalBossSpawner)
        {
            if (portal != null)
                return HarmonyPatches.Items.BossPortalAuthorityPatches.Execute(portal);
            if (finalPortal != null)
                return CountFinalBoss(HarmonyPatches.Items.BossPortalAuthorityPatches.Execute(finalPortal));
            if (ghostLeave != null)
                return HarmonyPatches.Items.BossPortalAuthorityPatches.Execute(ghostLeave);
            if (finalBossSpawner != null)
                return HarmonyPatches.Items.BossPortalAuthorityPatches.Execute(finalBossSpawner);
            return false;
        }

        // The final portal only opens once the final boss is dead.
        private static bool CountFinalBoss(bool accepted)
        {
            if (accepted)
                Party.TeamQuests.OnFinalBossBeaten();
            return accepted;
        }

        // Checks types in the same order as ExecutePortalInteraction, so the kind we send is the
        // one that runs. Includes inactive children, the rig can still be hidden. None means it
        // isn't a portal.
        private static PortalKind GetPortalKind(GameObject go)
        {
            if (!go)
                return PortalKind.None;
            if (go.GetComponent<InteractablePortal>() != null)
                return PortalKind.Portal;
            if (go.GetComponent<InteractablePortalFinal>() != null)
                return PortalKind.PortalFinal;
            if (go.GetComponentInChildren<InteractableGhostBossLeave>(true) != null)
                return PortalKind.GhostBossLeave;
            if (go.GetComponentInChildren<InteractableBossSpawnerFinal>(true) != null)
                return PortalKind.BossSpawnerFinal;
            return PortalKind.None;
        }

        private static bool ShouldReviveOnPortalUse(GameObject go) =>
            GetPortalKind(go) is PortalKind.Portal or PortalKind.PortalFinal or PortalKind.BossSpawnerFinal;

        public void RegisterClientObject(int id, GameObject go)
        {
            if (!go) return;

            if (_objectToId.ContainsKey(go.Pointer))
            {
                ModLogger.Warning($"[SpawnedObjectManager] Client object {go.name} already registered");
                return;
            }

            _idToObject[id] = go;
            _objectToId[go.Pointer] = (go, id);

            if (id >= _nextObjectId)
            {
                _nextObjectId = id + 1;
            }

            ModLogger.Msg($"[SpawnedObjectManager] Client registered object ID {id}");

            RegisterBossPortalFor(go, id);
        }

        public GameObject GetObject(int id)
        {
            _idToObject.TryGetValue(id, out var go);
            return go;
        }

        public int GetObjectId(GameObject go)
        {
            if (!go) return -1;
            return _objectToId.TryGetValue(go.Pointer, out var entry) ? entry.Id : -1;
        }

        public bool TryGetObjectId(GameObject go, out int id)
        {
            id = GetObjectId(go);
            return id != -1;
        }

        private void UnregisterObject(int id)
        {
            if (_idToObject.TryGetValue(id, out var go))
            {
                _idToObject.Remove(id);
                if (go is not null) _objectToId.Remove(go.Pointer);
            }

            // Remove it here too, or a later snapshot would bring it back.
            for (int i = _pendingSpawns.Count - 1; i >= 0; i--)
            {
                if (_pendingSpawns[i].Id == id)
                    _pendingSpawns.RemoveAt(i);
            }
        }

        #endregion

        #region Network Broadcasting

        public void BroadcastPendingSpawns()
        {
            if (_pendingSpawns.Count == 0) return;

            ModLogger.Msg($"[SpawnedObjectManager] Broadcasting {_pendingSpawns.Count} objects");

            var msg = new SpawnedObjectBatchMessage
            {
                Spawns = new List<SpawnedObjectData>(_pendingSpawns.Count)
            };

            foreach (var pending in _pendingSpawns)
            {
                msg.Spawns.Add(new SpawnedObjectData
                {
                    Id = pending.Id,
                    PrefabName = pending.PrefabName,
                    Position = pending.Position,
                    Rotation = pending.Rotation,
                    Scale = pending.Scale,
                    SubType = pending.SubType
                });
            }

            SteamNetworkServer.Instance?.BroadcastMessage(msg);
        }

        // Sends every object to one client. Also sent when empty, because the client waits for it.
        public void SendSnapshotTo(CSteamID client, int snapshotSyncId)
        {
            var msg = new SpawnedObjectBatchMessage
            {
                SnapshotSyncId = snapshotSyncId,
                Spawns = new List<SpawnedObjectData>(_pendingSpawns.Count)
            };

            foreach (var pending in _pendingSpawns)
            {
                msg.Spawns.Add(new SpawnedObjectData
                {
                    Id = pending.Id,
                    PrefabName = pending.PrefabName,
                    Position = pending.Position,
                    Rotation = pending.Rotation,
                    Scale = pending.Scale,
                    SubType = pending.SubType
                });
            }

            ModLogger.Msg($"[SpawnedObjectManager] Sending world snapshot ({msg.Spawns.Count} objects, round {snapshotSyncId}) to {client.m_SteamID}");
            SteamNetworkServer.Instance?.SendMessage(msg, client);
        }

        // Server: a client wants the world. Send it now if the floor is done, otherwise once it is,
        // so they never get half a map.
        public void RequestWorldSnapshot(CSteamID client, int round)
        {
            if (_worldGenerationComplete)
            {
                SendSnapshotTo(client, round);
                return;
            }

            if (!_pendingSnapshotRequests.Contains(client))
                _pendingSnapshotRequests.Add(client);

            ModLogger.Msg($"[SpawnedObjectManager] Snapshot request from {client.m_SteamID} queued until world generation completes.");
        }

        // Server: call once everything on the floor has spawned, including objects that register in
        // Start(). Sends the waiting snapshots.
        public void MarkWorldGenerationComplete(int round)
        {
            if (_worldGenerationComplete)
                return;

            _worldGenerationComplete = true;
            ModLogger.Msg($"[SpawnedObjectManager] World generation complete ({_pendingSpawns.Count} objects); flushing {_pendingSnapshotRequests.Count} queued snapshot request(s).");

            foreach (var client in _pendingSnapshotRequests)
                SendSnapshotTo(client, round);

            _pendingSnapshotRequests.Clear();
        }

        internal void HandleSpawnedObjectBatch(SpawnedObjectBatchMessage msg)
        {
            if (msg?.Spawns == null) return;

            // No prefabs yet, so keep the batch for later. It keeps its SnapshotSyncId, so the
            // ready check still works.
            if (!_prefabsRegistered)
            {
                _deferredBatches.Add(msg);
                return;
            }

            ProcessSpawnedObjectBatch(msg);
        }

        private void ProcessSpawnedObjectBatch(SpawnedObjectBatchMessage msg)
        {
            ModLogger.Msg($"[SpawnedObjectManager] Client spawning {msg.Spawns.Count} objects");

            foreach (var data in msg.Spawns)
            {
                SpawnClientObject(data);
            }

            // That was the full snapshot. Remember the round so PlayerSceneManager can continue.
            if (msg.SnapshotSyncId > 0 && msg.SnapshotSyncId > _appliedSnapshotSyncId)
            {
                _appliedSnapshotSyncId = msg.SnapshotSyncId;
                ModLogger.Msg($"[SpawnedObjectManager] Applied world snapshot for round {msg.SnapshotSyncId} ({msg.Spawns.Count} objects).");
            }
        }

        private void SpawnClientObject(SpawnedObjectData data)
        {
            // The host may send the snapshot more than once, so skip what we already have.
            if (_idToObject.ContainsKey(data.Id))
                return;

            GameObject prefab = GetPrefabByName(data.PrefabName);

            if (!prefab)
            {
                ModLogger.Warning($"[SpawnedObjectManager] CLIENT: Prefab not found for '{data.PrefabName}' - skipping");
                return;
            }

            // Spawn it at the right position from the start. Awake runs during Instantiate and
            // saves positions (charge shrine effects do).
            using var replay = HarmonyPatches.Unity.UnityObjectPatches.BeginWorldReplay();
            var instance = Object.Instantiate(prefab, data.Position, data.Rotation);

            if (instance)
            {
                instance.transform.localScale = data.Scale;

                ApplySubTypeData(instance, data.SubType, prefab);

                RegisterClientObject(data.Id, instance);

                if (instance.GetComponentInChildren<InteractableBossSpawner>(true) != null)
                    ModLogger.Diag($"[WorldReplay] Created boss activation portal; object={data.Id}, prefab={data.PrefabName}, position={data.Position}.");

                ModLogger.Msg($"[SpawnedObjectManager] Client registered object ID {data.Id}");
            }
            else
                ModLogger.Warning($"[WorldReplay] Object creation returned null; object={data.Id}, prefab={data.PrefabName}.");
        }

        // Charge shrine: 1 normal, 2 golden. ShadyGuy/Microwave: rarity + 1, 0 means no data.
        // Start() rolls the rarity again (IDA), so also save it for the InteractablePatches Start
        // patch.
        private void ApplySubTypeData(GameObject instance, int subTypeValue, GameObject prefab)
        {
            if (subTypeValue <= 0) return;

            var shrine = instance.GetComponentInChildren<ChargeShrine>(true);
            if (shrine)
            {
                shrine.isGolden = subTypeValue == 2;
                var prefabShrine = prefab.GetComponentInChildren<ChargeShrine>(true);
                // Also undoes gold that we rolled ourselves.
                if (shrine.meshRenderer)
                {
                    if (shrine.isGolden)
                        shrine.meshRenderer.sharedMaterial = shrine.goldMaterial;
                    else if (prefabShrine && prefabShrine.meshRenderer)
                        shrine.meshRenderer.sharedMaterial = prefabShrine.meshRenderer.sharedMaterial;
                }
                ModLogger.Diag($"[WorldReplay] Applied host charge-shrine rarity; golden={shrine.isGolden}.");
                return;
            }

            EItemRarity rarity = (EItemRarity)(subTypeValue - 1);

            var shadyGuy = instance.GetComponentInChildren<InteractableShadyGuy>();
            if (shadyGuy)
            {
                shadyGuy.rarity = rarity;
                HarmonyPatches.Items.NetworkRarityState.SetPending(shadyGuy.Pointer, rarity);
                ModLogger.Msg($"[SpawnedObjectManager] Pre-set ShadyGuy rarity to {rarity}");
                return;
            }

            var microwave = instance.GetComponentInChildren<InteractableMicrowave>();
            if (microwave)
            {
                microwave.rarity = rarity;
                HarmonyPatches.Items.NetworkRarityState.SetPending(microwave.Pointer, rarity);
                ModLogger.Msg($"[SpawnedObjectManager] Pre-set Microwave rarity to {rarity}");
            }
        }

        private GameObject GetPrefabByName(string prefabName)
        {
            var cleanName = prefabName.Trim();
            if (cleanName.EndsWith("(Clone)"))
            {
                cleanName = cleanName.Substring(0, cleanName.Length - 7);
            }

            var prefab = GetPrefabFromRegistry(cleanName);
            if (prefab != null)
            {
                return prefab;
            }

            // Slow, but catches the odd ones.
            ModLogger.Warning($"[SpawnedObjectManager] Prefab '{cleanName}' not in registry, searching game components...");

            try
            {
                var spawner = GetSpawner();
                var currentMap = MapController.currentMap;

                if (spawner)
                {
                    if (spawner.chest && prefabName.StartsWith(spawner.chest.name))
                        return spawner.chest;

                    if (spawner.chestFree && prefabName.StartsWith(spawner.chestFree.name))
                        return spawner.chestFree;
                }

                if (currentMap?.shrines != null)
                {
                    foreach (var shrine in currentMap.shrines)
                    {
                        if (shrine && prefabName.StartsWith(shrine.name))
                        {
                            return shrine;
                        }
                    }
                }

                if (EffectManager.Instance?.bananaQuest && prefabName.StartsWith(EffectManager.Instance.bananaQuest.name))
                    return EffectManager.Instance.bananaQuest;

                var randomPlacer = GetRandomPlacer();
                if (randomPlacer?.randomObjects != null)
                {
                    foreach (var randomObj in randomPlacer.randomObjects)
                    {
                        if (randomObj?.prefabs != null)
                        {
                            foreach (var prefab2 in randomObj.prefabs)
                            {
                                if (prefab2 && prefabName.StartsWith(prefab2.name))
                                {
                                    return prefab2;
                                }
                            }
                        }
                    }
                }

                ModLogger.Warning($"[SpawnedObjectManager] No prefab found for '{prefabName}'");
                return null;
            }
            catch (Exception ex)
            {
                ModLogger.Error($"[SpawnedObjectManager] Error finding prefab '{prefabName}': {ex}");
                return null;
            }
        }

        #endregion

        #region Interaction Synchronization

        public void BroadcastObjectUsed(GameObject objectGO, ulong playerSteamId)
        {
            int id = GetObjectId(objectGO);
            if (id == -1)
            {
                ModLogger.Warning("[SpawnedObjectManager] Tried to broadcast interaction for unregistered object");
                return;
            }

            var msg = new InteractableUsedMessage
            {
                PlayerSteamId = playerSteamId,
                ObjectId = id
            };

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                SteamNetworkServer.Instance?.BroadcastMessage(msg);
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                SteamNetworkClient.Instance?.SendMessage(msg);
            }

            ModLogger.Msg($"[SpawnedObjectManager] Player {playerSteamId} used object {id}");
        }

        #endregion

        #region Cleanup

        public void Dispose()
        {
            _disposed = true;
            CoroutineRunner.Stop(_portalTransitionRecovery);
            _portalTransitionRecovery = null;
            _idToObject.Clear();
            _stageTransitionCommitted = false;
            _objectToId.Clear();
            _bossSpawnerByPortalId.Clear();
            _bossPortalIdBySpawnerPtr.Clear();
            _activatedBossPortalIds.Clear();
            _countedRemoteUseIds.Clear();
            _unlockedBossPortalIds.Clear();
            _consumedPortalIds.Clear();
            _pendingSpawns.Clear();
            _deferredBatches.Clear();
            _prefabRegistry.Clear();
            _prefabsRegistered = false;
            _nextObjectId = 0;
            _spawnerCache = null;
            _randomPlacerCache = null;
            ModLogger.Msg("[SpawnedObjectManager] State cleared");
        }

        #endregion
    }

    #region Data Structures

    [Serializable]
    public struct SpawnedObjectData
    {
        public int Id;
        public string PrefabName;
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 Scale;
        public int SubType;
    }

    #endregion
}
