using BepInEx.Configuration;
using UnityEngine;

namespace GolfWithYourFriendsPlus.Features.GhostTrail;

public static class GhostTrailConfig
{
    private const string Section = "GhostTrail";

    public static ConfigEntry<bool> Enabled { get; private set; }
    public static ConfigEntry<float> TrailWidth { get; private set; }
    public static ConfigEntry<string> TrailColor { get; private set; }

    private static Color? _cachedColor;
    private static string _cachedColorHex;

    public static void Init(ConfigFile config)
    {
        Enabled = config.Bind(Section, "Enabled", true,
            "Enable the ghost trail feature");

        TrailWidth = config.Bind(Section, "TrailWidth", 0.15f,
            "Width of the ghost trail line");

        TrailColor = config.Bind(Section, "TrailColor", "FF4C4C",
            "Trail color as hex RGB (e.g. FF4C4C for red)");
    }

    public static Color GetTrailColor()
    {
        var hex = TrailColor.Value;

        // Cache parsed color — only re-parse if hex changed
        if (_cachedColor.HasValue && _cachedColorHex == hex)
            return _cachedColor.Value;

        _cachedColorHex = hex;

        if (hex.StartsWith("#"))
            hex = hex.Substring(1);

        if (hex.Length == 6 &&
            byte.TryParse(hex.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte r) &&
            byte.TryParse(hex.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte g) &&
            byte.TryParse(hex.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b))
        {
            _cachedColor = new Color(r / 255f, g / 255f, b / 255f, 0.6f);
        }
        else
        {
            _cachedColor = new Color(1f, 0.3f, 0.3f, 0.6f);
        }

        return _cachedColor.Value;
    }
}
