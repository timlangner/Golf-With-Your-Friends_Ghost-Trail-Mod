using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace GolfWithYourFriendsPlus.Features.ShotGuide;

public static class ShotGuideManager
{
    private const float SampleInterval = 0.02f; // 50Hz
    private const int MaxPositions = 2000;

    // Saved guides: key = "course|hole", value = recorded trajectory positions
    private static readonly Dictionary<string, Vector3[]> s_savedShots = new();

    // Current recording state
    private static readonly List<Vector3> s_currentRecording = new();
    private static float s_sampleTimer;
    private static Vector3 s_lastRecordedPos;
    private static bool s_recording;

    // Best stroke count per hole (to know when to overwrite)
    private static readonly Dictionary<string, int> s_bestStrokes = new();

    // Saved power (hit force) per hole
    private static readonly Dictionary<string, float> s_savedPower = new();

    // Guide line rendering
    private static GameObject s_lineGo;
    private static LineRenderer s_lineRenderer;
    private static bool s_lineVisible;

    private static string FilePath =>
        Path.Combine(Paths.ConfigPath, "gwyf_shot_guides.txt");

    public static void Init()
    {
        Load();
    }

    // ── Recording ──────────────────────────────────────────────────

    public static void StartRecording()
    {
        s_currentRecording.Clear();
        s_sampleTimer = 0f;
        s_lastRecordedPos = Vector3.zero;
        s_recording = true;
    }

    public static void StopRecording()
    {
        s_recording = false;
    }

    public static void RecordPosition(Vector3 position, float deltaTime)
    {
        if (!s_recording)
            return;

        if (float.IsNaN(position.x) || float.IsNaN(position.y) || float.IsNaN(position.z))
            return;
        if (float.IsInfinity(position.x) || float.IsInfinity(position.y) || float.IsInfinity(position.z))
            return;

        s_sampleTimer += deltaTime;
        if (s_sampleTimer < SampleInterval)
            return;

        s_sampleTimer = 0f;

        if (Vector3.Distance(s_lastRecordedPos, position) < 0.01f)
            return;

        if (s_currentRecording.Count >= MaxPositions)
            return;

        s_lastRecordedPos = position;
        s_currentRecording.Add(position);
    }

    public static Vector3[] GetCurrentRecording()
    {
        return s_currentRecording.Count > 1 ? s_currentRecording.ToArray() : null;
    }

    // ── Persistence ────────────────────────────────────────────────

    /// <summary>
    /// Save a shot guide for a specific hole. Only overwrites if strokes beat existing best.
    /// </summary>
    public static bool SaveShot(string course, int hole, int strokes, float hitForce, Vector3[] positions)
    {
        if (string.IsNullOrEmpty(course) || hole <= 0 || positions == null || positions.Length < 2)
            return false;

        string key = MakeKey(course, hole);

        // Only save if this beats or matches existing best stroke count
        if (s_bestStrokes.TryGetValue(key, out int existingStrokes) && strokes > existingStrokes)
            return false;

        s_savedShots[key] = positions;
        s_bestStrokes[key] = strokes;
        if (hitForce > 0f)
            s_savedPower[key] = hitForce;
        Save();

        Plugin.Log.LogInfo($"ShotGuide: saved guide for {course} hole {hole} ({strokes} strokes, power={hitForce:F1}, {positions.Length} points)");
        return true;
    }

    /// <summary>
    /// Force-save the current recording for a hole regardless of stroke count.
    /// </summary>
    public static bool ForceSaveCurrentRecording(string course, int hole, int strokes)
    {
        var positions = GetCurrentRecording();
        if (positions == null)
            return false;

        string key = MakeKey(course, hole);
        s_savedShots[key] = positions;
        s_bestStrokes[key] = strokes;
        Save();

        Plugin.Log.LogInfo($"ShotGuide: force-saved guide for {course} hole {hole} ({positions.Length} points)");
        return true;
    }

    public static Vector3[] GetSavedShot(string course, int hole)
    {
        return s_savedShots.TryGetValue(MakeKey(course, hole), out var positions) ? positions : null;
    }

    public static bool HasSavedShot(string course, int hole)
    {
        return s_savedShots.ContainsKey(MakeKey(course, hole));
    }

    public static int GetSavedStrokes(string course, int hole)
    {
        return s_bestStrokes.TryGetValue(MakeKey(course, hole), out int strokes) ? strokes : -1;
    }

    public static float GetSavedPower(string course, int hole)
    {
        return s_savedPower.TryGetValue(MakeKey(course, hole), out float power) ? power : 0f;
    }

    private static string MakeKey(string course, int hole)
    {
        return $"{course}|{hole}";
    }

    // ── Guide Line Rendering ───────────────────────────────────────

    public static void ShowGuideLine(Vector3[] positions)
    {
        if (positions == null || positions.Length < 2)
            return;

        try
        {
            EnsureLineCreated();

            s_lineRenderer.startColor = new Color(0.1f, 1f, 0.2f, 0.8f);
            s_lineRenderer.endColor = new Color(0.1f, 1f, 0.2f, 0.8f);
            s_lineRenderer.startWidth = 0.15f;
            s_lineRenderer.endWidth = 0.15f;
            s_lineRenderer.positionCount = positions.Length;

            var il2cppPositions = new Il2CppStructArray<Vector3>(positions.Length);
            for (int i = 0; i < positions.Length; i++)
                il2cppPositions[i] = positions[i];

            s_lineRenderer.SetPositions(il2cppPositions);
            s_lineGo.SetActive(true);
            s_lineVisible = true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"ShotGuide: failed to show guide line: {ex.Message}");
        }
    }

    public static void HideGuideLine()
    {
        if (!ReferenceEquals(s_lineGo, null) && s_lineGo.Pointer != IntPtr.Zero)
        {
            try { s_lineGo.SetActive(false); }
            catch { /* destroyed externally */ }
        }
        s_lineVisible = false;
    }

    public static bool IsGuideLineVisible
    {
        get
        {
            // If the GameObject was destroyed externally (scene transition),
            // reset the flag so the line gets recreated next time
            if (s_lineVisible)
            {
                bool goAlive = !ReferenceEquals(s_lineGo, null) && s_lineGo.Pointer != IntPtr.Zero;
                if (!goAlive)
                    s_lineVisible = false;
            }
            return s_lineVisible;
        }
    }

    private static void EnsureLineCreated()
    {
        bool goAlive = !ReferenceEquals(s_lineGo, null) && s_lineGo.Pointer != IntPtr.Zero;
        bool lrAlive = !ReferenceEquals(s_lineRenderer, null) && s_lineRenderer.Pointer != IntPtr.Zero;

        if (goAlive && lrAlive)
            return;

        s_lineGo = new GameObject("ShotGuideLine");
        s_lineGo.hideFlags = HideFlags.HideAndDontSave;
        UnityEngine.Object.DontDestroyOnLoad(s_lineGo);

        s_lineRenderer = s_lineGo.AddComponent<LineRenderer>();
        s_lineRenderer.useWorldSpace = true;

        var shader = Shader.Find("Sprites/Default");
        if (shader != null)
            s_lineRenderer.material = new Material(shader);

        s_lineRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        s_lineRenderer.receiveShadows = false;

        s_lineGo.SetActive(false);
    }

    // ── Disk Persistence ───────────────────────────────────────────
    // Format per line: course|hole|strokes|power|x1,y1,z1;x2,y2,z2;...

    private static void Save()
    {
        try
        {
            using var writer = new StreamWriter(FilePath, false);
            foreach (var kvp in s_savedShots)
            {
                int strokes = s_bestStrokes.TryGetValue(kvp.Key, out int s) ? s : 0;
                float power = s_savedPower.TryGetValue(kvp.Key, out float p) ? p : 0f;
                writer.Write(kvp.Key);
                writer.Write('|');
                writer.Write(strokes);
                writer.Write('|');
                writer.Write(power.ToString("F2", CultureInfo.InvariantCulture));

                var positions = kvp.Value;
                for (int i = 0; i < positions.Length; i++)
                {
                    writer.Write(i == 0 ? '|' : ';');
                    writer.Write(positions[i].x.ToString("G6", CultureInfo.InvariantCulture));
                    writer.Write(',');
                    writer.Write(positions[i].y.ToString("G6", CultureInfo.InvariantCulture));
                    writer.Write(',');
                    writer.Write(positions[i].z.ToString("G6", CultureInfo.InvariantCulture));
                }

                writer.WriteLine();
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"ShotGuide: save failed: {ex.Message}");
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

                // Format: course|hole|strokes|power|positions
                // Key is "course|hole", so find the pattern
                var firstPipe = trimmed.IndexOf('|');
                if (firstPipe <= 0) continue;

                var secondPipe = trimmed.IndexOf('|', firstPipe + 1);
                if (secondPipe <= firstPipe) continue;

                var thirdPipe = trimmed.IndexOf('|', secondPipe + 1);
                if (thirdPipe <= secondPipe) continue;

                var fourthPipe = trimmed.IndexOf('|', thirdPipe + 1);

                string key = trimmed.Substring(0, secondPipe);
                string strokesStr;
                float power = 0f;
                string positionsStr;

                if (fourthPipe > thirdPipe)
                {
                    // New format: course|hole|strokes|power|positions
                    strokesStr = trimmed.Substring(secondPipe + 1, thirdPipe - secondPipe - 1);
                    string powerStr = trimmed.Substring(thirdPipe + 1, fourthPipe - thirdPipe - 1);
                    float.TryParse(powerStr, NumberStyles.Float, CultureInfo.InvariantCulture, out power);
                    positionsStr = trimmed.Substring(fourthPipe + 1);
                }
                else
                {
                    // Old format: course|hole|strokes|positions (no power)
                    strokesStr = trimmed.Substring(secondPipe + 1, thirdPipe - secondPipe - 1);
                    positionsStr = trimmed.Substring(thirdPipe + 1);
                }

                if (!int.TryParse(strokesStr, out int strokes))
                    continue;

                var pointStrs = positionsStr.Split(';');
                var positions = new List<Vector3>();

                foreach (var pointStr in pointStrs)
                {
                    var parts = pointStr.Split(',');
                    if (parts.Length != 3) continue;

                    if (float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
                        float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) &&
                        float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                    {
                        positions.Add(new Vector3(x, y, z));
                    }
                }

                if (positions.Count >= 2)
                {
                    s_savedShots[key] = positions.ToArray();
                    s_bestStrokes[key] = strokes;
                    if (power > 0f)
                        s_savedPower[key] = power;
                    loaded++;
                }
            }

            if (loaded > 0)
                Plugin.Log.LogInfo($"ShotGuide: loaded {loaded} saved guides from disk");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"ShotGuide: load failed: {ex.Message}");
        }
    }
}
