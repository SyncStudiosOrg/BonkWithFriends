using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Megabonk.BonkWithFriends.Networking.Messages;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
internal sealed class NetworkMessageAttribute : Attribute {
    internal readonly MessageType Type;
    internal readonly MessageSendFlags SendFlags;

    internal NetworkMessageAttribute(MessageType messageType, MessageSendFlags sendFlags) {
        if (messageType == MessageType.None)
            throw new ArgumentOutOfRangeException(nameof(messageType));

        Type = messageType;
        SendFlags = sendFlags;
    }
}
