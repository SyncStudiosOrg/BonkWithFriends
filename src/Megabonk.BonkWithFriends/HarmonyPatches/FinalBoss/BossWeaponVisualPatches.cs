using Megabonk.BonkWithFriends.Steam;
using System;
using System.Collections.Generic;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using Assets.Scripts.Managers;
using Assets.Scripts.Saves___Serialization.Progression.Achievements;
using Assets.Scripts.Utility;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.FinalBoss;

// Each player sends their own boss weapon animation. Other machines only move the icons and never
// touch anyone's inventory.
[HarmonyPatch]
internal static class BossWeaponVisualPatches
{
    private sealed class Visual
    {
        internal Component Component;
        internal Transform Transform, Owner, Boss;
        internal Vector3 Offset;
        internal float Height, HoverTime, MoveTime, Scale, Timer, MoveUpTimer;
        internal int Phase;
        internal bool Returning;
    }

    private sealed class Pending
    {
        internal BossWeaponVisualMessage Message;
        internal float Expires;
    }

    private static readonly Dictionary<IntPtr, Visual> Visuals = new();
    private static readonly Dictionary<ulong, ulong> LastSequence = new();
    private static readonly List<Pending> PendingVisuals = new();
    private static bool _bossScope;
    private static ulong _sequence;
    private static float _nextAttempt;

    [HarmonyPrefix]
    [HarmonyPatch(typeof(FinalFightController), nameof(FinalFightController.TakeWeapon))]
    [HarmonyPatch(typeof(FinalFightController), nameof(FinalFightController.GiveWeaponBack))]
    private static void BeginBossVisual(out bool __state)
    {
        __state = _bossScope;
        _bossScope = true;
    }

    [HarmonyFinalizer]
    [HarmonyPatch(typeof(FinalFightController), nameof(FinalFightController.TakeWeapon))]
    [HarmonyPatch(typeof(FinalFightController), nameof(FinalFightController.GiveWeaponBack))]
    private static void EndBossVisual(bool __state) => _bossScope = __state;

    [HarmonyPostfix]
    [HarmonyPatch(typeof(EffectManager), nameof(EffectManager.TakeItem))]
    private static void TakeItem(UnlockableBase __0, Vector3 __2, float __3, float __4, float __5)
        => Publish(__0, false, __2, __3, __4, __5);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(EffectManager), nameof(EffectManager.GiveItem))]
    private static void GiveItem(UnlockableBase __0) => Publish(__0, true, default, 0f, 0f, 0f);

    private static void Publish(UnlockableBase data, bool returning, Vector3 offset, float hover, float move, float scale)
    {
        if (!_bossScope || SteamNetworkManager.Mode == SteamNetworkMode.None ||
            !EnemyMessageStamp.IsCurrent(EnemyMessageStamp.SessionId, EnemyMessageStamp.RoundId))
            return;
        var weapon = data?.TryCast<WeaponData>();
        if (weapon == null)
            return;
        var msg = new BossWeaponVisualMessage
        {
            SessionId = EnemyMessageStamp.SessionId, RoundId = EnemyMessageStamp.RoundId,
            Owner = LocalSteamIdentity.UserId.m_SteamID, Sequence = ++_sequence,
            Weapon = (int)weapon.eWeapon, Returning = returning, TargetOffset = offset,
            HoverTime = hover, MoveTime = move, Scale = scale
        };
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            SteamNetworkServer.Instance?.BroadcastMessage(msg);
        else
            SteamNetworkClient.Instance?.SendMessage(msg);
    }

    [NetworkMessageHandler(MessageType.BossWeaponVisual)]
    private static void Receive(SteamNetworkMessage message)
    {
        var msg = message.Deserialize<BossWeaponVisualMessage>();
        if (SteamNetworkManager.Mode == SteamNetworkMode.None ||
            !EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId) || msg.Sequence == 0 ||
            !Finite(msg.TargetOffset) || !float.IsFinite(msg.HoverTime) || !float.IsFinite(msg.MoveTime) ||
            !float.IsFinite(msg.Scale) || (!msg.Returning && (msg.HoverTime <= 0 || msg.MoveTime <= 0 || msg.Scale <= 0)))
            return;
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            msg.Owner = message.SteamUserId.m_SteamID;
        if (msg.Owner == 0 || msg.Owner == LocalSteamIdentity.UserId.m_SteamID ||
            (LastSequence.TryGetValue(msg.Owner, out ulong last) && msg.Sequence <= last))
            return;
        LastSequence[msg.Owner] = msg.Sequence;
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, message.SteamUserId);

        if (PendingVisuals.Count >= 64)
        {
            ModLogger.Warning("[BossWeaponVisual] Dropped cosmetic event: 64 animations are already waiting for scene readiness.");
            return;
        }
        PendingVisuals.Add(new Pending { Message = msg, Expires = Time.unscaledTime + 5f });
        _nextAttempt = 0f;
    }

    internal static void Tick()
    {
        if (PendingVisuals.Count == 0)
            return;
        float now = Time.unscaledTime;
        if (now < _nextAttempt)
            return;
        _nextAttempt = now + 0.2f;
        for (int i = PendingVisuals.Count - 1; i >= 0; i--)
        {
            var pending = PendingVisuals[i];
            var msg = pending.Message;
            if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId))
                PendingVisuals.RemoveAt(i);
            else if (now >= pending.Expires)
            {
                ModLogger.Warning($"[BossWeaponVisual] Animation expired waiting for owner/boss; owner={msg.Owner}, weapon={msg.Weapon}, returning={msg.Returning}.");
                PendingVisuals.RemoveAt(i);
            }
            else if (Create(msg))
                PendingVisuals.RemoveAt(i);
        }
    }

    private static bool Create(BossWeaponVisualMessage msg)
    {
        var owner = MatchContext.Current?.RemotePlayers?.GetPlayer(new CSteamID(msg.Owner));
        var boss = MusicController.Instance?.finalFightController?.boss;
        var effects = EffectManager.Instance;
        if (!owner)
            return false;
        // The boss only disables the owner's weapon. Hide the aura on our copy while it's taken.
        Combat.AuraSyncPatches.SetRemoteAuraActive(msg.Owner, msg.Weapon, msg.Returning);
        if (!effects || (!msg.Returning && !boss))
            return false;
        var data = DataManager.Instance?.GetWeapon((EWeapon)msg.Weapon);
        if (data == null)
            return true;
        GameObject obj = null;
        try
        {
            obj = UnityEngine.Object.Instantiate(msg.Returning ? effects.giveItemWui : effects.stealItemWui);
            var visual = new Visual { Owner = owner.transform, Boss = boss ? boss.transform : null,
                Transform = obj.transform, Returning = msg.Returning, Offset = msg.TargetOffset,
                // Same height as vanilla's WUI animations.
                Height = Assets.Scripts.Actors.Player.MyPlayer.Instance.height };
            if (msg.Returning)
            {
                var wui = obj.GetComponent<ReturnWeaponWui>();
                wui.Set(data);
                visual.Component = wui; visual.HoverTime = wui.floatAbovePlayerHeadTime;
                visual.MoveTime = wui.scaleDownTime; visual.Scale = wui.scale;
            }
            else
            {
                var wui = obj.GetComponent<StealWeaponWui>();
                wui.Set(data, visual.Boss, msg.TargetOffset, msg.HoverTime, msg.MoveTime, msg.Scale, false);
                visual.Component = wui; visual.HoverTime = wui.floatAbovePlayerHeadTime;
                visual.MoveTime = wui.moveTime; visual.Scale = wui.scale;
            }
            visual.Transform.position = visual.Owner.position;
            Visuals[visual.Component.Pointer] = visual;
            ModLogger.Diag($"[BossWeaponVisual] Created remote animation; owner={msg.Owner}, weapon={msg.Weapon}, returning={msg.Returning}.");
        }
        catch (Exception ex)
        {
            if (obj) UnityEngine.Object.Destroy(obj);
            ModLogger.Warning($"[BossWeaponVisual] Could not create animation; owner={msg.Owner}, weapon={msg.Weapon}.", ex);
        }
        return true;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(StealWeaponWui), "Update")]
    [HarmonyPatch(typeof(ReturnWeaponWui), "Update")]
    private static bool Update(Component __instance)
    {
        if (!Visuals.TryGetValue(__instance.Pointer, out var v))
            return true;
        if (!v.Owner || !v.Transform || (!v.Returning && !v.Boss))
        {
            Remove(__instance.Pointer, v);
            return false;
        }
        float dt = MyTime.deltaTime;
        float scaleLerp = Mathf.Clamp01(Time.deltaTime * 4f);
        Vector3 owner = v.Owner.position;
        if (v.Phase == 0)
        {
            v.Transform.localScale = Vector3.Lerp(v.Transform.localScale, Vector3.one * v.Scale, scaleLerp);
            v.Timer = Mathf.Clamp01(v.Timer + dt / Mathf.Max(0.001f, v.HoverTime));
            v.MoveUpTimer = Mathf.Clamp01(v.MoveUpTimer + dt / Mathf.Max(0.001f, Mathf.Min(0.75f, v.HoverTime)));
            v.Transform.position = owner + Vector3.up * (v.Height * InOutCirc(v.MoveUpTimer));
            if (v.Timer >= 1f) { v.Phase = 1; v.Timer = 0f; }
        }
        else
        {
            v.Timer = Mathf.Clamp01(v.Timer + dt / Mathf.Max(0.001f, v.MoveTime));
            Vector3 aboveHead = owner + Vector3.up * v.Height;
            if (v.Returning)
            {
                v.Transform.position = Vector3.Lerp(aboveHead, owner, InOutCirc(v.Timer));
                v.Transform.localScale = Vector3.Lerp(v.Transform.localScale, Vector3.zero, scaleLerp);
            }
            else
            {
                float eased = v.Timer < 0.5f ? 2f * v.Timer * v.Timer : 1f - Mathf.Pow(-2f * v.Timer + 2f, 2f) * 0.5f;
                v.Transform.position = Vector3.Lerp(aboveHead, v.Boss.position + v.Offset, eased);
                v.Transform.localScale = Vector3.one * (v.Scale * (1f - eased));
            }
            if (v.Timer >= 1f) Remove(__instance.Pointer, v);
        }
        return false;
    }

    private static float InOutCirc(float t) => t < 0.5f
        ? (1f - Mathf.Sqrt(Mathf.Max(0f, 1f - 4f * t * t))) * 0.5f
        : (Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow(-2f * t + 2f, 2f))) + 1f) * 0.5f;
    private static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

    private static void Remove(IntPtr pointer, Visual v)
    {
        Visuals.Remove(pointer);
        if (v.Component) UnityEngine.Object.Destroy(v.Component.gameObject);
    }

    internal static void ClearState()
    {
        foreach (var v in Visuals.Values)
            if (v.Component) UnityEngine.Object.Destroy(v.Component.gameObject);
        Visuals.Clear(); PendingVisuals.Clear(); LastSequence.Clear();
        _sequence = 0; _bossScope = false; _nextAttempt = 0;
    }
}
