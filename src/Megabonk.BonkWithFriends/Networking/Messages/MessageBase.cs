using Megabonk.BonkWithFriends.IO;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

namespace Megabonk.BonkWithFriends.Networking.Messages;

internal abstract class MessageBase : INetworkSerializable, IAsyncNetworkSerializable {
    public virtual void Deserialize(NetworkReader networkReader) {

    }

    public virtual void Serialize(NetworkWriter networkWriter) {

    }

    public virtual async ValueTask DeserializeAsync(NetworkReader networkReader) {

    }

    public virtual async ValueTask SerializeAsync(NetworkWriter networkWriter) {

    }

    internal static (MessageType type, MessageSendFlags sendFlags) GetMessageTypeAndSendFlags(Type t) {
        if (t == null)
            throw new ArgumentNullException(nameof(t));

        if (!t.IsSubclassOf(typeof(MessageBase)))
            throw new ArgumentException(nameof(t));

        var networkMessageAttribute = t.GetCustomAttribute<NetworkMessageAttribute>();
        if (networkMessageAttribute == null)
            throw new NullReferenceException(nameof(networkMessageAttribute));

        return (networkMessageAttribute.Type, networkMessageAttribute.SendFlags);
    }
}
