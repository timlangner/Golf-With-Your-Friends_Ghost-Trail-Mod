using BepInEx.Configuration;

namespace GolfWithYourFriendsPlus.Features.ShotStats;

public static class ShotStatsConfig
{
    private const string Section = "ShotStats";

    public static ConfigEntry<bool> Enabled { get; private set; }
    public static ConfigEntry<bool> ShowHUD { get; private set; }

    public static void Init(ConfigFile config)
    {
        Enabled = config.Bind(Section, "Enabled", true,
            "Enable the shot stats HUD feature");

        ShowHUD = config.Bind(Section, "ShowHUD", true,
            "Show the shot stats HUD overlay during gameplay");
    }
}
