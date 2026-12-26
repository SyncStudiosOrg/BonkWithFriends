using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.Networking.Handlers;

public static class ChargeShrineSystem
{
    [NetworkMessageHandler(MessageType.StartChargingShrine)]
    private static void HandleStartChargingShrine(SteamNetworkMessage message)
    {
        var msg = message.Deserialize<StartChargingShrineMessage>();
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server &&
            msg.PlayerSteamId != message.SteamUserId.m_SteamID)
            return;

        bool isFirstCharger = ChargeShrineState.AddCharger(msg.ShrineObjectId, msg.PlayerSteamId);

        if (isFirstCharger)
        {
            TriggerShrineEnter(msg.ShrineObjectId);
        }
        else
        {
            ChargeShrineState.ApplyChargeSpeed(msg.ShrineObjectId);
        }

        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
        {
            SteamNetworkServer.Instance?.BroadcastMessage(msg);
            ModLogger.Msg($"[ChargeShrineSystem] Player {msg.PlayerSteamId} started charging shrine {msg.ShrineObjectId}. First: {isFirstCharger}");
        }
    }

    [NetworkMessageHandler(MessageType.StopChargingShrine)]
    private static void HandleStopChargingShrine(SteamNetworkMessage message)
    {
        var msg = message.Deserialize<StopChargingShrineMessage>();
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server &&
            msg.PlayerSteamId != message.SteamUserId.m_SteamID)
            return;

        bool noChargersRemain = ChargeShrineState.RemoveCharger(msg.ShrineObjectId, msg.PlayerSteamId);

        if (noChargersRemain)
        {
            TriggerShrineExit(msg.ShrineObjectId);
        }
        else
        {
            ChargeShrineState.ApplyChargeSpeed(msg.ShrineObjectId);
        }

        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
        {
            SteamNetworkServer.Instance?.BroadcastMessage(msg);
            ModLogger.Msg($"[ChargeShrineSystem] Player {msg.PlayerSteamId} stopped charging shrine {msg.ShrineObjectId}. Empty: {noChargersRemain}");
        }
    }

    private static void TriggerShrineEnter(int shrineObjectId)
    {
        var go = Managers.MatchContext.Current?.SpawnedObjects.GetObject(shrineObjectId);
        if (!go)
        {
            ModLogger.Warning($"[ChargeShrineSystem] Shrine object {shrineObjectId} not found");
            return;
        }

        var shrine = go.GetComponent<ChargeShrine>();
        if (!shrine)
        {
            ModLogger.Warning($"[ChargeShrineSystem] ChargeShrine component not found on object {shrineObjectId}");
            return;
        }

        var spawnedObjects = Managers.MatchContext.Current?.SpawnedObjects;
        if (spawnedObjects == null)
            return;

        using (spawnedObjects.SuppressNetworkMessages())
        {
            shrine.OnTriggerEnter();
        }
    }

    internal static void OnPlayerDisconnected(ulong playerSteamId)
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
            return;

        foreach (int shrineObjectId in ChargeShrineState.GetShrinesChargedBy(playerSteamId))
        {
            bool noChargersRemain = ChargeShrineState.RemoveCharger(shrineObjectId, playerSteamId);
            if (noChargersRemain)
                TriggerShrineExit(shrineObjectId);
            else
                ChargeShrineState.ApplyChargeSpeed(shrineObjectId);

            SteamNetworkServer.Instance?.BroadcastMessage(new StopChargingShrineMessage
            {
                ShrineObjectId = shrineObjectId,
                PlayerSteamId = playerSteamId
            });
        }
    }

    private static void TriggerShrineExit(int shrineObjectId)
    {
        var go = Managers.MatchContext.Current?.SpawnedObjects.GetObject(shrineObjectId);
        if (!go)
        {
            ModLogger.Warning(
                $"[ChargeShrineSystem] Shrine object {shrineObjectId} not found");
            return;
        }

        var shrine = go.GetComponent<ChargeShrine>();
        if (!shrine)
        {
            ModLogger.Warning($"[ChargeShrineSystem] ChargeShrine component not found on object {shrineObjectId}");
            return;
        }

        var spawnedObjects = Managers.MatchContext.Current?.SpawnedObjects;
        if (spawnedObjects == null)
            return;

        using (spawnedObjects.SuppressNetworkMessages())
        {
            shrine.OnTriggerExit();
        }
    }
}
