using Megabonk.BonkWithFriends.IO;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

// The host cleared a challenge shrine. Every client spawns its own chest.
[NetworkMessage(MessageType.ChallengeShrineCompleted, MessageSendFlags.ReliableNoNagle)]
internal sealed class ChallengeShrineCompletedMessage : MessageBase
{
    internal ulong SessionId;
    internal int RoundId, ShrineId;
    internal Vector3 ChestPosition;

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SessionId); writer.Write(RoundId); writer.Write(ShrineId);
        writer.WriteVector3(ChestPosition);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SessionId = reader.ReadUInt64(); RoundId = reader.ReadInt32();
        ShrineId = reader.ReadInt32(); ChestPosition = reader.ReadVector3();
    }
}
