using Megabonk.BonkWithFriends.IO;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Megabonk.BonkWithFriends.Networking;

internal interface IAsyncNetworkSerializable {
    internal ValueTask SerializeAsync(NetworkWriter networkWriter);
    internal ValueTask DeserializeAsync(NetworkReader networkReader);
}
