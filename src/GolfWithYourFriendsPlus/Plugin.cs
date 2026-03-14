using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using GolfWithYourFriendsPlus.Features.GhostTrail;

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

        Log.LogInfo($"{PluginName} v{PluginVersion} loaded.");
    }
}
