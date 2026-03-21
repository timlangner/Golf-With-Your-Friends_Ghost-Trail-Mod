using HarmonyLib;
using ExitGames.Client.Photon;

namespace GolfWithYourFriendsPlus.Features.Reconnect;

[HarmonyPatch(typeof(LoadBalancingPeer), nameof(LoadBalancingPeer.OpCreateRoom))]
static class ReconnectPatches
{
    static void Prefix(EnterRoomParams opParams)
    {
        if (!ReconnectConfig.Enabled.Value) return;

        var opts = opParams?.RoomOptions;
        if (opts == null) return;

        opts.PlayerTtl = ReconnectConfig.PlayerTtlMs.Value;
        opts.EmptyRoomTtl = ReconnectConfig.EmptyRoomTtlMs.Value;
        Plugin.Log.LogInfo(
            $"Reconnect: set PlayerTTL={opts.PlayerTtl}ms, EmptyRoomTTL={opts.EmptyRoomTtl}ms");
    }
}
