using Megabonk.BonkWithFriends.IO;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.EnemyExplosion, MessageSendFlags.ReliableNoNagle)]
internal sealed class EnemyExplosionMessage : MessageBase
{
    internal ulong SessionId, Sequence;
    internal int RoundId;
    internal bool Blast;
    internal Vector3 Position;
    internal float Radius, Damage, Knockback;
    public override void Serialize(NetworkWriter w)
    {
        w.Write(SessionId); w.Write(RoundId); w.Write(Sequence); w.Write(Blast);
        w.WriteVector3(Position); w.Write(Radius); w.Write(Damage); w.Write(Knockback);
    }
    public override void Deserialize(NetworkReader r)
    {
        SessionId = r.ReadUInt64(); RoundId = r.ReadInt32(); Sequence = r.ReadUInt64(); Blast = r.ReadBoolean();
        Position = r.ReadVector3(); Radius = r.ReadSingle(); Damage = r.ReadSingle(); Knockback = r.ReadSingle();
    }
}

[NetworkMessage(MessageType.TornadoState, MessageSendFlags.ReliableNoNagle)]
internal sealed class TornadoStateMessage : MessageBase
{
    internal ulong SessionId;
    internal int RoundId;
    internal uint Id, Sequence;
    internal bool Alive;
    internal Vector3 Position, Velocity, Scale;
    internal float Age, Remaining, FadeTime, ScaleMultiplier, Force;
    public override void Serialize(NetworkWriter w)
    {
        w.Write(SessionId); w.Write(RoundId); w.Write(Id); w.Write(Sequence); w.Write(Alive);
        w.WriteVector3(Position); w.WriteVector3(Velocity); w.WriteVector3(Scale);
        w.Write(Age); w.Write(Remaining); w.Write(FadeTime); w.Write(ScaleMultiplier); w.Write(Force);
    }
    public override void Deserialize(NetworkReader r)
    {
        SessionId = r.ReadUInt64(); RoundId = r.ReadInt32(); Id = r.ReadUInt32(); Sequence = r.ReadUInt32(); Alive = r.ReadBoolean();
        Position = r.ReadVector3(); Velocity = r.ReadVector3(); Scale = r.ReadVector3();
        Age = r.ReadSingle(); Remaining = r.ReadSingle(); FadeTime = r.ReadSingle(); ScaleMultiplier = r.ReadSingle(); Force = r.ReadSingle();
    }
}
