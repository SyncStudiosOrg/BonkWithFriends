using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Client;

// The client has registered its prefabs. The host answers with the waiting spawns.
[NetworkMessage(MessageType.PrefabReady, MessageSendFlags.ReliableNoNagle)]
internal sealed class ClientPrefabsReadyMessage : MessageBase
{
    public ClientPrefabsReadyMessage() { }

    public override void Serialize(NetworkWriter networkWriter)
    {
        // no data
    }

    public override void Deserialize(NetworkReader networkReader)
    {
        // nothing to read
    }
}
