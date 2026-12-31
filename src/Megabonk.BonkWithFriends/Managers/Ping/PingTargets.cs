using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Ping;

// Finds pinged enemies and objects by their network id, and their names.
internal static class PingTargets
{
    private const int MaxParents = 6;

    internal static Enemy FindEnemy(uint id)
    {
        var match = MatchContext.Current;
        var enemy = SteamNetworkManager.Mode == SteamNetworkMode.Server
            ? match?.HostEnemies.GetTrackedEnemy(id)
            : match?.RemoteEnemies.GetEnemy(id);
        return enemy && !enemy.IsDead() ? enemy : null;
    }

    internal static GameObject FindObject(int id) => MatchContext.Current?.SpawnedObjects.GetObject(id);

    internal static bool TryGetEnemy(Collider collider, out Enemy enemy, out uint id)
    {
        id = 0;
        var manager = EnemyManager.Instance;
        if (!manager || !manager.GetEnemy(collider, out enemy) || !enemy || enemy.IsDead())
        {
            enemy = null;
            return false;
        }

        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
        {
            id = enemy.id;
            return FindEnemy(id);
        }
        return MatchContext.Current?.RemoteEnemies.TryGetNetworkId(enemy, out id) == true;
    }

    internal static bool TryGetObject(Collider collider, out int id)
    {
        id = -1;
        var objects = MatchContext.Current?.SpawnedObjects;
        var interactable = collider.GetComponentInParent<BaseInteractable>();
        if (objects == null || !interactable)
            return false;

        // The object with the id can be a parent of the part you interact with.
        var current = interactable.transform;
        for (int i = 0; i < MaxParents && current; i++)
        {
            if (objects.TryGetObjectId(current.gameObject, out id))
                return true;
            current = current.parent;
        }
        return false;
    }

    internal static string NameOf(Enemy enemy)
    {
        string name = enemy.enemyData ? enemy.enemyData.GetName() : null;
        if (string.IsNullOrWhiteSpace(name))
            name = "Enemy";
        return enemy.IsElite() && !enemy.IsBoss() ? $"Elite {name}" : name;
    }

    // The game only has the full prompt ("Open chest (50 gold)"), so use our own short names.
    internal static string NameOf(GameObject target)
    {
        var interactable = target.GetComponentInChildren<BaseInteractable>(true);
        if (!interactable)
            return "Object";

        return interactable.GetIl2CppType().Name switch
        {
            "InteractableChest" => "Chest",
            "ChargeShrine" => "Charge shrine",
            "InteractableShrineBalance" => "Balance shrine",
            "InteractableShrineChallenge" => "Challenge shrine",
            "InteractableShrineCursed" => "Cursed shrine",
            "InteractableShrineGreed" => "Greed shrine",
            "InteractableShrineMagnet" => "Magnet shrine",
            "InteractableShrineMoai" => "Moai",
            "InteractableShadyGuy" => "Shady guy",
            "InteractableMicrowave" => "Microwave",
            "InteractablePot" => "Pot",
            "InteractableBossSpawner" or "InteractableBossSpawnerFinal" => "Boss portal",
            "InteractablePortal" or "InteractablePortalFinal" => "Portal",
            "InteractableCoffin" => "Coffin",
            "InteractableCrypt" => "Crypt",
            "InteractableCryptLeave" or "InteractableGhostBossLeave" => "Exit",
            "InteractableGravestone" or "InteractableDesertGrave" => "Grave",
            "InteractableSkeletonKingStatue" => "Statue",
            "InteractableTumbleWeed" => "Tumbleweed",
            "InteractableEgg" => "Egg",
            "InteractableCage" => "Cage",
            "InteractableCageKey" => "Cage key",
            "InteractableGift" => "Gift",
            "InteractableBoombox" => "Boombox",
            "InteractableBananarang" => "Bananarang",
            _ => "Object"
        };
    }
}
