using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using GolfWithYourFriendsPlus.Features.GhostTrail;
using GolfWithYourFriendsPlus.Features.PersonalBest;
using GolfWithYourFriendsPlus.Features.Reconnect;
using GolfWithYourFriendsPlus.Features.ShotStats;
using HarmonyLib;

namespace GolfWithYourFriendsPlus;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public class Plugin : BasePlugin
{
    public const string PluginGuid = "com.golfplus.golfwithyourfriendsplus";
    public const string PluginName = "GolfWithYourFriendsPlus";
    public const string PluginVersion = "0.1.0";

    internal static new ManualLogSource Log;

    public override void Load()
    {
        Log = base.Log;
        Log.LogInfo($"{PluginName} v{PluginVersion} loading...");

        GhostTrailConfig.Init(Config);
        AddComponent<GhostTrailController>();

        ReconnectConfig.Init(Config);
        ReconnectManager.Init();

        PersonalBestConfig.Init(Config);
        PersonalBestManager.Init();

        ShotStatsConfig.Init(Config);

        var harmony = new Harmony(PluginGuid);
        harmony.PatchAll();

        AddComponent<ReconnectController>();
        AddComponent<PersonalBestController>();
        AddComponent<ShotStatsController>();

        Log.LogInfo($"{PluginName} v{PluginVersion} loaded.");
    }
}
