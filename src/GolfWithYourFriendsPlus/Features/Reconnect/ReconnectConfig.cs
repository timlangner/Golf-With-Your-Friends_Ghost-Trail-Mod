using BepInEx.Configuration;

namespace GolfWithYourFriendsPlus.Features.Reconnect;

public static class ReconnectConfig
{
    private const string Section = "Reconnect";

    public static ConfigEntry<bool> Enabled { get; private set; }
    public static ConfigEntry<int> PlayerTtlMs { get; private set; }
    public static ConfigEntry<int> EmptyRoomTtlMs { get; private set; }
    public static ConfigEntry<int> MaxRetries { get; private set; }
    public static ConfigEntry<float> RetryDelaySeconds { get; private set; }

    public static void Init(ConfigFile config)
    {
        Enabled = config.Bind(Section, "Enabled", true,
            "Enable the reconnect feature");

        PlayerTtlMs = config.Bind(Section, "PlayerTtlMs", 120000,
            "Time in ms a disconnected player's slot is kept (default: 2 min)");

        EmptyRoomTtlMs = config.Bind(Section, "EmptyRoomTtlMs", 30000,
            "Time in ms an empty room stays alive (default: 30s)");

        MaxRetries = config.Bind(Section, "MaxRetries", 5,
            "Max reconnection attempts per reconnect");

        RetryDelaySeconds = config.Bind(Section, "RetryDelaySeconds", 5.0f,
            "Delay in seconds between retry attempts");
    }
}
