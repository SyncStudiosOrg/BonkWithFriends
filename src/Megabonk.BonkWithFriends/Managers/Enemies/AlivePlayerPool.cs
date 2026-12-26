using System.Collections.Generic;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;

namespace Megabonk.BonkWithFriends.Managers.Enemies
{
    internal static class AlivePlayerPool
    {
        // Clears dst and fills it with every living player, host included. Returns false if there
        // are none.
        internal static bool Fill(List<NetworkedPlayer> dst)
        {
            dst.Clear();

            var ctx = Managers.MatchContext.Current;
            if (ctx == null)
                return false;

            ctx.RemotePlayers.FillAlivePlayers(dst);

            if (ctx.LocalPlayer.IsInitialized &&
                ctx.LocalPlayer.LocalPlayer != null &&
                !ctx.LocalPlayer.LocalPlayerState.IsDead)
            {
                dst.Add(ctx.LocalPlayer.LocalPlayer);
            }

            return dst.Count > 0;
        }
    }
}