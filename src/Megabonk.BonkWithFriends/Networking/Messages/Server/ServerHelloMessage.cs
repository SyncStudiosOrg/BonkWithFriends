using BepInEx;
using Megabonk.BonkWithFriends.IO;

using Semver;

using System;
using System.Reflection;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.ServerHello, MessageSendFlags.ReliableNoNagle)]
internal sealed class ServerHelloMessage : MessageBase {
    internal SemVersion SemVersion { get; private set; }

    public ServerHelloMessage() {

    }

    internal ServerHelloMessage(SemVersion semVersion) {
        if (semVersion == null)
            throw new ArgumentNullException(nameof(semVersion));

        SemVersion = semVersion;
    }

    internal void RetrieveSemVersion() {
        if (SemVersion != null)
            throw new InvalidOperationException(nameof(SemVersion));

        var currentAssembly = Assembly.GetExecutingAssembly();
        if (currentAssembly == null)
            return;

        var pluginInfo = typeof(BonkWithFriendsMod).GetCustomAttribute<BepInPlugin>();
        if (pluginInfo == null || !Semver.SemVersion.TryParse(pluginInfo.Version.ToString(), SemVersionStyles.Strict, out var parsed))
            return;

        SemVersion = parsed;
    }

    public override void Serialize(NetworkWriter networkWriter) {
        if (SemVersion == null)
            throw new NullReferenceException(nameof(SemVersion));

        var major = SemVersion.Major;
        var minor = SemVersion.Minor;
        var patch = SemVersion.Patch;

        networkWriter.Write(major);
        networkWriter.Write(minor);
        networkWriter.Write(patch);
    }

    public override void Deserialize(NetworkReader networkReader) {
        var major = networkReader.ReadInt32();
        var minor = networkReader.ReadInt32();
        var patch = networkReader.ReadInt32();

        SemVersion = new SemVersion(major, minor, patch);
    }
}
