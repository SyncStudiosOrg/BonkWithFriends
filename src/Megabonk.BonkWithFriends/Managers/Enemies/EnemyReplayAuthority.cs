using System.Collections.Generic;
using Assets.Scripts.Actors;
using Assets.Scripts.Actors.Enemies;

namespace Megabonk.BonkWithFriends.Managers.Enemies;

// Allows one replayed change at a time, not everything its callbacks touch.
internal static class EnemyReplayAuthority
{
    private static readonly Stack<(Enemy Enemy, DamageContainer Damage)> DamageReplays = new();
    private static readonly Stack<Enemy> DeathReplays = new();

    internal static bool IsReplayingDamage => DamageReplays.Count > 0;
    internal static bool IsReplayingDeath => DeathReplays.Count > 0;

    internal static void BeginDamage(Enemy enemy, DamageContainer damage) => DamageReplays.Push((enemy, damage));
    internal static void EndDamage() { if (DamageReplays.Count > 0) DamageReplays.Pop(); }
    // Il2CppInterop makes a new DamageContainer wrapper for each patch, so comparing references
    // never matches. Compare the native pointers.
    internal static bool AllowsDamage(Enemy enemy, DamageContainer damage)
    {
        if (DamageReplays.Count == 0 || damage == null) return false;
        var top = DamageReplays.Peek();
        return top.Enemy == enemy && top.Damage != null && top.Damage.Pointer == damage.Pointer;
    }

    internal static void BeginDeath(Enemy enemy) => DeathReplays.Push(enemy);
    internal static void EndDeath() { if (DeathReplays.Count > 0) DeathReplays.Pop(); }
    internal static bool AllowsDeath(Enemy enemy) => DeathReplays.Count > 0 && DeathReplays.Peek() == enemy;

    internal static void Reset()
    {
        DamageReplays.Clear();
        DeathReplays.Clear();
    }
}
