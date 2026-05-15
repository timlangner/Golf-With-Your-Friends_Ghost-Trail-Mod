using BepInEx.Configuration;

namespace GolfWithYourFriendsPlus.Features.ShapeChaos;

public static class ShapeChaosConfig
{
    private const string Section = "ShapeChaos";

    public static ConfigEntry<bool> Enabled { get; private set; }
    public static ConfigEntry<int> TurnsDuration { get; private set; }
    public static ConfigEntry<float> CooldownSeconds { get; private set; }
    public static ConfigEntry<int> ForcedShapeIndex { get; private set; }

    public static void Init(ConfigFile config)
    {
        Enabled = config.Bind(Section, "Enabled", true,
            "Enable the shape chaos feature (press F8 to randomize other players' ball shapes)");

        TurnsDuration = config.Bind(Section, "TurnsDuration", 3,
            "How many turns the forced shape lasts (1-255)");

        CooldownSeconds = config.Bind(Section, "CooldownSeconds", 5f,
            "Cooldown between activations in seconds");

        ForcedShapeIndex = config.Bind(Section, "ForcedShapeIndex", -1,
            "Specific shape to force (-1 = random). 0=Ball, 1=Egg, 2=Cube, 3=Cylinder, 4=Cone, 5=Icosphere, 6=Puck, 7=Star, 8=Bauble, 9=Acorn");
    }
}
