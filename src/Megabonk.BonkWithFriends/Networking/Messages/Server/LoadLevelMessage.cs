using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared
{
    [NetworkMessage(MessageType.LoadStage, MessageSendFlags.Reliable)]
    internal sealed class LoadStageMessage : MessageBase
    {
        public int StageIndex { get; set; }
        // Only change in Endless.
        public int Map { get; set; }
        public int MapsCleared { get; set; }

        public override void Serialize(NetworkWriter writer)
        {
            writer.Write(StageIndex);
            writer.Write(Map);
            writer.Write(MapsCleared);
        }

        public override void Deserialize(NetworkReader reader)
        {
            StageIndex = reader.ReadInt32();
            Map = reader.ReadInt32();
            MapsCleared = reader.ReadInt32();
        }
    }

    // The host is loading the final boss stage. The game only does this through
    // InteractableBossSpawnerFinal's coroutine, so a client that missed the portal message would be
    // stuck. Like LoadStageMessage, but there's only one final stage, so no data.
    [NetworkMessage(MessageType.LoadFinalStage, MessageSendFlags.Reliable)]
    internal sealed class LoadFinalStageMessage : MessageBase
    {
        public override void Serialize(NetworkWriter writer)
        {
        }

        public override void Deserialize(NetworkReader reader)
        {
        }
    }
}