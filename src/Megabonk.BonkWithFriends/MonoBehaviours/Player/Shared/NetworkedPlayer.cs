using Megabonk.BonkWithFriends;

using System.Collections.Generic;
using System.Linq;

using Assets.Scripts._Data;
using Assets.Scripts._Data.Hats;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Objects.Pooling;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Player;
using Megabonk.BonkWithFriends.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.MonoBehaviours.Player
{
    [RegisterTypeInIl2Cpp]
    public class NetworkedPlayer : MonoBehaviour
    {
        public ulong SteamId { get; private set; }
        public bool IsLocalPlayer { get; private set; }
        public bool IsHost { get; private set; }

        public ECharacter Character { get; private set; }

        public GameObject ModelInstance { get; private set; }
        public Rigidbody CachedRigidbody { get; private set; }
        // Only used from managed code.
        [HideFromIl2Cpp]
        public RemoteCombatState CombatState { get; private set; }

        public PlayerState State;

        // Child objects for the local player. OnDestroy must remove them, because
        // LocalPlayerManager.Dispose only destroys this component. Otherwise they keep running and
        // throw in GetVelocity() after a disconnect.
        private GameObject _movementBroadcasterGO;
        private GameObject _animationBroadcasterGO;
        private readonly Dictionary<string, Transform> _modelTransformsByName =
            new(System.StringComparer.Ordinal);
        // Only transforms of the local player go in here, not every projectile's. Cleared when the
        // visuals are rebuilt or destroyed.
        private readonly Dictionary<System.IntPtr, Transform> _remoteTransformMappings = new();
        private System.IntPtr _mappingLocalRoot;
        private RemotePlayerInterpolation _remotePlayerInterpolation;
        private RemoteAnimationController _remoteAnimationController;

        private PlayerInventory inventory { get; set; }

        // Our copy of this player's weapons and stats. Null until the visuals are set up.
        public PlayerInventory Inventory => inventory;


        public void Initialize(ulong steamId, bool isLocal, bool isHost)
        {
            SteamId = steamId;
            IsLocalPlayer = isLocal;
            IsHost = isHost;

            if (IsLocalPlayer)
            {
                var playerRenderer = GetComponentInChildren<PlayerRenderer>();
                if (playerRenderer && playerRenderer.characterData)
                {
                    Character = playerRenderer.characterData.eCharacter;
                }

                _movementBroadcasterGO = new GameObject("PlayerMovementBroadcaster");
                _movementBroadcasterGO.transform.SetParent(transform);
                _movementBroadcasterGO.AddComponent<PlayerMovementBroadcaster>().Initialize(steamId);

                _animationBroadcasterGO = new GameObject("PlayerAnimationBroadcaster");
                _animationBroadcasterGO.transform.SetParent(transform);
                _animationBroadcasterGO.AddComponent<PlayerAnimationBroadcaster>().Initialize(steamId);

                if (IsHost)
                {

                }
            }
        }

        private void OnDestroy()
        {
            ClearVisualCache();

            // Destroying this component doesn't remove them.
            if (_movementBroadcasterGO != null)
            {
                UnityEngine.Object.Destroy(_movementBroadcasterGO);
                _movementBroadcasterGO = null;
            }

            if (_animationBroadcasterGO != null)
            {
                UnityEngine.Object.Destroy(_animationBroadcasterGO);
                _animationBroadcasterGO = null;
            }

            // Take this inventory off the game's static events (PlayerStatsNew.A_StatUpdate,
            // PlayerMovement.A_Landed, Pickup.A_PickupTriggered, Enemy.A_Damage,
            // PlayerXp.A_LevelUp). Only PlayerInventory.Cleanup() does that. Otherwise the old
            // avatar keeps listening in the next run, throws "Failed to get stat: MaxHealth" while
            // the new inventory is being built, and MyPlayer.StartPlayer never finishes.
            if (inventory != null)
            {
                try
                {
                    inventory.Cleanup();
                    ModLogger.Msg($"[NetworkedPlayer] Cleaned up avatar PlayerInventory for {SteamId}");
                }
                catch (System.Exception ex)
                {
                    ModLogger.Error("[NetworkedPlayer] PlayerInventory.Cleanup failed", ex);
                }

                inventory = null;
            }
        }

        public void SetupVisuals(ECharacter character, ESkinType skinType, EHat hat)
        {
            // SetupVisuals can replace the model, so drop references to the old one.
            ClearVisualCache();

            bool modelInstantiated = TryInstantiateCharacterModel(character, skinType, hat);

            if (!modelInstantiated)
            {
                return;
            }
        }

        private bool TryInstantiateCharacterModel(ECharacter character, ESkinType skinType, EHat hat)
        {
            try
            {
                if (!DataManager.Instance || !PoolManager.Instance)
                {
                    ModLogger.Warning($"[NetworkedPlayer] Cannot initialize player inventory: data manager or pool manager is unavailable; player={SteamId}.");
                    return false;
                }

                var charData = DataManager.Instance.GetCharacterData(character);
                ModelInstance = Instantiate(charData.prefab, this.transform);

                // The constructor adds the starting weapon and fires the static A_WeaponAdded. Push
                // the context so AuraSyncPatches knows it's this player's and not ours.
                using (RemotePlayerContext.Push(SteamId))
                {
                    inventory = new PlayerInventory(charData);
                }

                // This PlayerHealth subscribed to the local player's events (see OnDestroy). It
                // would react to our stats, pickups, landings and level-ups, and HealthUI would
                // show its HP instead of ours. The real HP comes from PlayerStateMessage, so
                // unsubscribe. PlayerHealth.OnDestroy only removes those five events (IDA), and
                // Cleanup() can safely do it again.
                inventory.playerHealth?.OnDestroy();

                ModelInstance.name = $"{character}_Visual";
                ModelInstance.transform.SetParent(transform);
                ModelInstance.transform.localPosition = new Vector3(0, -1.92f, 0);
                ModelInstance.transform.localRotation = Quaternion.identity;
                ModelInstance.SetActive(true);

                var playerRenderer = ModelInstance.AddComponent<PlayerRenderer>();
                playerRenderer.SetCharacter(charData, inventory, Vector3.zero);

                if (skinType != ESkinType.Default)
                {
                    var allSkins = DataManager.Instance.GetSkins(character);
                    SkinData currentSkin = null;
                    foreach (var sk in allSkins)
                    {
                        if (sk.skinType == skinType)
                        {
                            currentSkin = sk;
                            break;
                        }
                    }

                    if (currentSkin != null)
                    {
                        playerRenderer.SetSkin(currentSkin);
                        var smr = ModelInstance.GetComponentInChildren<SkinnedMeshRenderer>();
                        if (smr != null)
                        {
                            smr.sharedMaterials = new Il2CppReferenceArray<Material>(playerRenderer.activeMaterials.ToArray());
                        }
                        ModLogger.Msg($"[NetworkedPlayer] Applied skin {skinType} to {character}");
                    }
                }

                playerRenderer.rendererObject.SetActive(false);

                // Must run after rendererObject is turned off. SetCharacter already put our own hat
                // on it, and this replaces that.
                ApplyHat(playerRenderer, hat);

                var rb = ModelInstance.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = false;
                rb.constraints = RigidbodyConstraints.FreezeRotation;
                CachedRigidbody = rb;

                var movementGo = new GameObject("RemotePlayerInterpolation");
                movementGo.transform.SetParent(transform);
                var interp = movementGo.AddComponent<RemotePlayerInterpolation>();
                // Debug: lets it log whether the model follows the root.
                interp.SetVisual(ModelInstance.transform);

                var animationGo = new GameObject("RemoteAnimationController");
                animationGo.transform.SetParent(transform);
                var animator = ModelInstance.GetComponent<Animator>();
                var animationController = animationGo.AddComponent<RemoteAnimationController>();
                animationController.Initialize(animator);

                var combatGo = new GameObject("RemoteCombatState");
                combatGo.transform.SetParent(transform);
                var combatState = combatGo.AddComponent<RemoteCombatState>();
                combatState.Initialize(this.SteamId, inventory);

                string playerName = SteamFriends.GetFriendPersonaName(new CSteamID(this.SteamId));

                var nameplateController = ModelInstance.AddComponent<NameplateController>();
                nameplateController.Initialize(playerName);


                foreach (var rend in ModelInstance.GetComponentsInChildren<Renderer>(true))
                {
                    rend.enabled = true;
                    rend.gameObject.SetActive(true);
                }

                RebuildVisualCache(interp, animationController);
                CombatState = combatState;

                return true;
            }
            catch (System.Exception ex)
            {
                ModLogger.Warning($"[NetworkedPlayer] Failed to instantiate character model; character={character}, player={SteamId}. Avatar creation was aborted.", ex);
                return false;
            }
        }

        [HideFromIl2Cpp]
        private void ClearVisualCache()
        {
            _modelTransformsByName.Clear();
            _remoteTransformMappings.Clear();
            _mappingLocalRoot = System.IntPtr.Zero;
            _remotePlayerInterpolation = null;
            _remoteAnimationController = null;
            CombatState = null;
        }

        [HideFromIl2Cpp]
        private void RebuildVisualCache(
            RemotePlayerInterpolation remotePlayerInterpolation,
            RemoteAnimationController remoteAnimationController)
        {
            ClearVisualCache();

            _remotePlayerInterpolation = remotePlayerInterpolation;
            _remoteAnimationController = remoteAnimationController;

            if (!ModelInstance)
                return;

            foreach (var candidate in ModelInstance.GetComponentsInChildren<Transform>(true))
            {
                if (!candidate)
                    continue;

                // Duplicate names: keep the first one found.
                _modelTransformsByName.TryAdd(candidate.name, candidate);
            }
        }

        [HideFromIl2Cpp]
        internal bool TryGetRemotePlayerInterpolation(
            out RemotePlayerInterpolation remotePlayerInterpolation)
        {
            remotePlayerInterpolation = _remotePlayerInterpolation;
            if (remotePlayerInterpolation)
                return true;

            _remotePlayerInterpolation = null;
            return false;
        }

        [HideFromIl2Cpp]
        internal bool TryGetRemoteAnimationController(
            out RemoteAnimationController remoteAnimationController)
        {
            remoteAnimationController = _remoteAnimationController;
            if (remoteAnimationController)
                return true;

            _remoteAnimationController = null;
            return false;
        }

        [HideFromIl2Cpp]
        internal bool TryMapLocalTransform(Transform localTransform, Transform localRoot, out Transform remoteTransform)
        {
            remoteTransform = null;
            if (_mappingLocalRoot != localRoot.Pointer)
            {
                _remoteTransformMappings.Clear();
                _mappingLocalRoot = localRoot.Pointer;
            }

            var key = localTransform.Pointer;
            if (_remoteTransformMappings.TryGetValue(key, out remoteTransform))
            {
                if (remoteTransform)
                    return true;
                _remoteTransformMappings.Remove(key);
            }

            if (localTransform != localRoot && !localTransform.IsChildOf(localRoot))
                return false;

            if (ModelInstance)
                TryGetModelTransform(localTransform.name, out remoteTransform);
            if (!remoteTransform)
                remoteTransform = transform;

            if (!remoteTransform)
                return false;

            // Child objects can come and go, so limit the size. After clearing they're just looked
            // up again.
            if (_remoteTransformMappings.Count >= 256)
                _remoteTransformMappings.Clear();
            _remoteTransformMappings[key] = remoteTransform;
            return true;
        }

        [HideFromIl2Cpp]
        internal bool TryGetModelTransform(string transformName, out Transform modelTransform)
        {
            if (!string.IsNullOrEmpty(transformName) &&
                _modelTransformsByName.TryGetValue(transformName, out modelTransform))
            {
                if (modelTransform)
                    return true;

                // Destroyed objects stay in the dictionary, so remove them.
                _modelTransformsByName.Remove(transformName);
            }

            modelTransform = null;
            return false;
        }

        // Puts the player's hat from the lobby data on their avatar. SetHat attaches it to a head
        // bone of the hidden model in playerRenderer.rendererObject, so it never shows. Move it to
        // the same bone on the visible model (SetHat/SetCharacter checked in IDA).
        private void ApplyHat(PlayerRenderer playerRenderer, EHat hat)
        {
            try
            {
                HatData hatData = null;
                if (hat != EHat.None && DataManager.Instance != null)
                    hatData = DataManager.Instance.GetHat(hat);

                // Replaces our own hat that SetCharacter put on. Null removes it.
                playerRenderer.SetHat(hatData);

                if (hatData == null)
                    return;

                var mount = playerRenderer.hatTransform;
                if (mount == null)
                    return;

                var visibleBone = FindVisibleHeadBone(playerRenderer);
                if (visibleBone != null)
                {
                    // false keeps the offsets SetHat just set from HatData.orientations.
                    mount.SetParent(visibleBone, false);
                }

                // Some hats change the body mesh. That happened on the hidden model, so copy it to
                // the visible one.
                var hiddenSmr = playerRenderer.renderer;
                var visibleSmr = FindVisibleSkinnedMeshRenderer(playerRenderer);
                if (hiddenSmr != null && visibleSmr != null && visibleSmr.sharedMesh != hiddenSmr.sharedMesh)
                    visibleSmr.sharedMesh = hiddenSmr.sharedMesh;

                ModLogger.Msg($"[NetworkedPlayer] Applied hat {hat} to {SteamId}");
            }
            catch (System.Exception ex)
            {
                ModLogger.Warning($"[NetworkedPlayer] Failed to apply hat {hat} for {SteamId}.", ex);
            }
        }

        // Head or neck bone of the visible model, not the hidden one in
        // playerRenderer.rendererObject. Matches lowercase names like the game's SetHat.
        private Transform FindVisibleHeadBone(PlayerRenderer playerRenderer)
        {
            var hiddenRoot = playerRenderer.rendererObject ? playerRenderer.rendererObject.transform : null;
            var mount = playerRenderer.hatTransform;

            Transform neck = null;
            foreach (var t in ModelInstance.GetComponentsInChildren<Transform>(true))
            {
                if (t == null || t == mount) continue;
                if (hiddenRoot != null && t.IsChildOf(hiddenRoot)) continue;

                string boneName = t.name.ToLowerInvariant();
                if (boneName == "head")
                    return t;
                if (boneName == "neck" && neck == null)
                    neck = t;
            }

            return neck;
        }

        private SkinnedMeshRenderer FindVisibleSkinnedMeshRenderer(PlayerRenderer playerRenderer)
        {
            var hiddenRoot = playerRenderer.rendererObject ? playerRenderer.rendererObject.transform : null;

            foreach (var smr in ModelInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null) continue;
                if (hiddenRoot != null && smr.transform.IsChildOf(hiddenRoot)) continue;
                return smr;
            }

            return null;
        }
    }
}
