using BepInEx.Configuration;

namespace GolfWithYourFriendsPlus.Features.PlayerStats;

public static class PlayerStatsConfig
{
    private const string Section = "PlayerStats";

    public static ConfigEntry<bool> Enabled { get; private set; }
    public static ConfigEntry<bool> ShowHUD { get; private set; }

    public static void Init(ConfigFile config)
    {
        Enabled = config.Bind(Section, "Enabled", true,
            "Enable the all-player stats HUD feature");

        ShowHUD = config.Bind(Section, "ShowHUD", true,
            "Show the all-player stats overlay during gameplay");
    }
}
