using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Models;

internal enum OrbType : byte
{
    Bleed = 0,
    Following = 1,
    Shooty = 2
}

public struct BossOrbModel
{
    public uint Id { get; set; }
    public Vector3 Position { get; set; }
}
