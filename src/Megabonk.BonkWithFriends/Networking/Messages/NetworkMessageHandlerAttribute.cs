using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Megabonk.BonkWithFriends.Networking.Messages;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Delegate)]
internal sealed class NetworkMessageHandlerAttribute : Attribute {
    internal readonly MessageType Type;

    internal NetworkMessageHandlerAttribute(MessageType messageType) {
        if (messageType == MessageType.None)
            throw new ArgumentOutOfRangeException(nameof(messageType));

        Type = messageType;
    }
}
