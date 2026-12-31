using System.Collections.Generic;
using Megabonk.BonkWithFriends.IO;
using Megabonk.BonkWithFriends.Managers;

namespace Megabonk.BonkWithFriends.Networking.Messages.Client;

// What this player has unlocked, so the host can share it with the team.
[NetworkMessage(MessageType.PlayerUnlocks, MessageSendFlags.ReliableNoNagle)]
internal sealed class PlayerUnlocksMessage : MessageBase
{
    internal List<UnlockId> Unlocks { get; set; } = new();

    public override void Serialize(NetworkWriter writer) => SharedUnlocks.Write(writer, Unlocks);

    public override void Deserialize(NetworkReader reader) => Unlocks = SharedUnlocks.Read(reader);
}
