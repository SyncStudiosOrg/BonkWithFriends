using Megabonk.BonkWithFriends.IO;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

// All the host's egg frogs are dead. Every client gets its own reward.
[NetworkMessage(MessageType.EggCompleted, MessageSendFlags.ReliableNoNagle)]
internal sealed class EggCompletedMessage : MessageBase
{
    internal ulong SessionId;
    internal int RoundId, EggId;
    internal Vector3 ChestPosition;

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SessionId); writer.Write(RoundId); writer.Write(EggId);
        writer.WriteVector3(ChestPosition);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SessionId = reader.ReadUInt64(); RoundId = reader.ReadInt32();
        EggId = reader.ReadInt32(); ChestPosition = reader.ReadVector3();
    }
}
