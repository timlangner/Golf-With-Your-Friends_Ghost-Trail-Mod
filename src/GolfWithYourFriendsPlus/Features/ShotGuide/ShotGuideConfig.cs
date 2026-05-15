using BepInEx.Configuration;

namespace GolfWithYourFriendsPlus.Features.ShotGuide;

public static class ShotGuideConfig
{
    private const string Section = "ShotGuide";

    public static ConfigEntry<bool> Enabled { get; private set; }
    public static ConfigEntry<bool> ShowGuide { get; private set; }
    public static ConfigEntry<bool> AutoSaveBest { get; private set; }

    public static void Init(ConfigFile config)
    {
        Enabled = config.Bind(Section, "Enabled", true,
            "Enable the shot guide feature (record and replay best shots)");

        ShowGuide = config.Bind(Section, "ShowGuide", true,
            "Show the saved shot trajectory as a guide line in the world");

        AutoSaveBest = config.Bind(Section, "AutoSaveBest", true,
            "Automatically save trajectories that beat the current best for a hole");
    }
}
