using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;

namespace GolfWithYourFriendsPlus.Features.PersonalBest;

public static class PersonalBestManager
{
    private static readonly Dictionary<string, int> s_bestScores = new();
    private static bool s_gameStatsLoaded;

    private static string FilePath =>
        Path.Combine(Paths.ConfigPath, "gwyf_personal_bests.txt");

    public static void Init()
    {
        Load();
    }

    /// <summary>
    /// Merge game stats into our dictionary. Game data wins if it's a better (lower) score
    /// than what we have, or if we have no data for that hole.
    /// </summary>
    public static void LoadGameStats(string courseName, int[] holeScores)
    {
        if (string.IsNullOrEmpty(courseName) || holeScores == null)
            return;

        int loaded = 0;
        for (int i = 0; i < holeScores.Length; i++)
        {
            int score = holeScores[i];
            if (score <= 0)
                continue;

            int hole = i + 1;
            string key = MakeKey(courseName, hole);

            if (!s_bestScores.TryGetValue(key, out int existing) || score < existing)
            {
                s_bestScores[key] = score;
                loaded++;
            }
        }

        s_gameStatsLoaded = true;
        Plugin.Log.LogInfo($"PersonalBest: loaded {loaded} game stats for '{courseName}'");
    }

    public static int GetBest(string course, int hole)
    {
        return s_bestScores.TryGetValue(MakeKey(course, hole), out int score) ? score : -1;
    }

    /// <summary>
    /// Record a hole score. Returns true if it's a new personal best.
    /// </summary>
    public static bool RecordHoleScore(string course, int hole, int strokes)
    {
        if (string.IsNullOrEmpty(course) || hole <= 0 || strokes <= 0)
            return false;

        string key = MakeKey(course, hole);

        if (s_bestScores.TryGetValue(key, out int existing) && strokes >= existing)
            return false;

        s_bestScores[key] = strokes;
        Plugin.Log.LogInfo($"PersonalBest: new PB on {course} hole {hole}: {strokes} strokes");

        // Only persist to disk if game stats weren't available (fallback mode)
        if (!s_gameStatsLoaded)
            Save();

        return true;
    }

    private static string MakeKey(string course, int hole)
    {
        return $"{course}|{hole}";
    }

    private static void Save()
    {
        try
        {
            using var writer = new StreamWriter(FilePath, false);
            foreach (var kvp in s_bestScores)
            {
                // Key is already "course|hole", just append "|score"
                writer.WriteLine($"{kvp.Key}|{kvp.Value}");
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"PersonalBest: save failed: {ex.Message}");
        }
    }

    private static void Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return;

            var lines = File.ReadAllLines(FilePath);
            int loaded = 0;
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed))
                    continue;

                // Format: courseName|holeNumber|bestScore
                var lastPipe = trimmed.LastIndexOf('|');
                if (lastPipe <= 0)
                    continue;

                var key = trimmed.Substring(0, lastPipe);
                var scoreStr = trimmed.Substring(lastPipe + 1);

                if (int.TryParse(scoreStr, out int score) && score > 0)
                {
                    s_bestScores[key] = score;
                    loaded++;
                }
            }

            if (loaded > 0)
                Plugin.Log.LogInfo($"PersonalBest: loaded {loaded} records from disk");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"PersonalBest: load failed: {ex.Message}");
        }
    }
}
