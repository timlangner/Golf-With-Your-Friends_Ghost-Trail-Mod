using BepInEx.Configuration;

namespace GolfWithYourFriendsPlus.Features.PersonalBest;

public static class PersonalBestConfig
{
    private const string Section = "PersonalBest";

    public static ConfigEntry<bool> Enabled { get; private set; }
    public static ConfigEntry<bool> ShowHUD { get; private set; }

    public static void Init(ConfigFile config)
    {
        Enabled = config.Bind(Section, "Enabled", true,
            "Enable the personal best tracker feature");

        ShowHUD = config.Bind(Section, "ShowHUD", true,
            "Show the personal best HUD overlay during gameplay");
    }
}
