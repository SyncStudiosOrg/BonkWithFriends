using Megabonk.BonkWithFriends.IO;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

[NetworkMessage(MessageType.ReliableBatch, MessageSendFlags.ReliableNoNagle)]
internal sealed class ReliableBatchMessage : MessageBase {
    private readonly List<MessageBase> _messages;

    internal ReliableBatchMessage() {
        _messages = new List<MessageBase>();
    }

    internal ReliableBatchMessage(List<MessageBase> messages) {
        if (messages is not { Count: > 0 })
            throw new ArgumentNullException(nameof(messages));

        _messages = messages;
    }

    public override void Serialize(NetworkWriter networkWriter) {
        foreach (var message in _messages) {
            message.Serialize(networkWriter);
        }
    }

    public override void Deserialize(NetworkReader networkReader) {
        foreach (var message in _messages) {
            message.Deserialize(networkReader);
        }
    }
}
