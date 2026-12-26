using Megabonk.BonkWithFriends.IO;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

[NetworkMessage(MessageType.BossWeaponVisual, MessageSendFlags.ReliableNoNagle)]
internal sealed class BossWeaponVisualMessage : MessageBase
{
    internal ulong SessionId, Owner, Sequence;
    internal int RoundId, Weapon;
    internal bool Returning;
    internal Vector3 TargetOffset;
    internal float HoverTime, MoveTime, Scale;

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SessionId); writer.Write(RoundId); writer.Write(Owner); writer.Write(Sequence);
        writer.Write(Weapon); writer.Write(Returning); writer.WriteVector3(TargetOffset);
        writer.Write(HoverTime); writer.Write(MoveTime); writer.Write(Scale);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SessionId = reader.ReadUInt64(); RoundId = reader.ReadInt32();
        Owner = reader.ReadUInt64(); Sequence = reader.ReadUInt64();
        Weapon = reader.ReadInt32(); Returning = reader.ReadBoolean(); TargetOffset = reader.ReadVector3();
        HoverTime = reader.ReadSingle(); MoveTime = reader.ReadSingle(); Scale = reader.ReadSingle();
    }
}
