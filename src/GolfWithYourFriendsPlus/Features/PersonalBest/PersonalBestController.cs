using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace GolfWithYourFriendsPlus.Features.PersonalBest;

public class PersonalBestController : MonoBehaviour
{
    private const float BallSearchInterval = 1f;
    private const float InitialSearchDelay = 10f;
    private const float TransitionCooldownDuration = 0.5f;
    private const float NewPbDisplayDuration = 4f;

    // Ball tracking (same pattern as GhostTrailController)
    private static BallMovement s_ball;
    private static IntPtr s_ballPtr;
    private static int s_lastHitCount;
    private static bool s_initialized;
    private static float s_searchCooldown = InitialSearchDelay;
    private static bool s_faulted;
    private static float s_transitionCooldown;

    // Hole/score tracking
    private static string s_courseName;
    private static int s_currentHole = 1;
    private static int s_currentStrokes;
    private static bool s_holeCompleted;       // Ball is in the hole (from IL2CPP)
    private static bool s_celebrationTriggered; // One-time flag per hole

    // HUD state
    private static float s_newPbTimer;

    // Game stats one-time read
    private static bool s_gameStatsAttempted;

    // PB celebration state
    private static int s_completedHole;
    private static int s_completedScore;

    // GUI recovery (OnGUI errors are transient, not permanent)
    private static int s_guiErrorCount;

    // GUI textures and styles
    private static Texture2D s_cardBgTex;
    private static Texture2D s_whiteTex;
    private static Texture2D s_celebBgTex;
    private static GUIStyle s_cardBgStyle;
    private static GUIStyle s_tintStyle;
    private static GUIStyle s_holeLabelStyle;
    private static GUIStyle s_holeValueStyle;
    private static GUIStyle s_headerStyle;
    private static GUIStyle s_valueStyle;
    private static GUIStyle s_diffUnderStyle;
    private static GUIStyle s_diffOverStyle;
    private static GUIStyle s_diffTiedStyle;
    private static GUIStyle s_celebBgStyle;
    private static GUIStyle s_celebTitleStyle;
    private static GUIStyle s_celebDetailStyle;

    static PersonalBestController()
    {
        ClassInjector.RegisterTypeInIl2Cpp<PersonalBestController>();
    }

    public PersonalBestController(IntPtr ptr) : base(ptr) { }

    private void Update()
    {
        if (s_faulted)
            return;

        try
        {
            UpdateInternal();
        }
        catch (Exception ex)
        {
            s_faulted = true;
            Plugin.Log.LogError($"PersonalBestController crashed and has been disabled: {ex}");
        }
    }

    private static void UpdateInternal()
    {
        if (!PersonalBestConfig.Enabled.Value)
            return;

        // Tick PB flash timer
        if (s_newPbTimer > 0f)
            s_newPbTimer -= Time.deltaTime;

        // During cooldown after a transition, wait for the game to stabilize.
        if (s_transitionCooldown > 0f)
        {
            s_transitionCooldown -= Time.deltaTime;
            return;
        }

        // Ball not found — search for it.
        if (!s_initialized || ReferenceEquals(s_ball, null) || s_ball.Pointer == IntPtr.Zero)
        {
            if (s_initialized)
                DropBallReference();

            s_searchCooldown -= Time.deltaTime;
            if (s_searchCooldown > 0f)
                return;

            s_searchCooldown = BallSearchInterval;
            TryFindBall();
            return;
        }

        // Read ALL IL2CPP properties in one block.
        int hitCount;
        bool holeCompleted;
        try
        {
            var transform = s_ball.transform;
            if (ReferenceEquals(transform, null) || transform.Pointer == IntPtr.Zero)
            {
                DropBallReference();
                return;
            }

            var player = s_ball.Player;
            if (ReferenceEquals(player, null) || player.Pointer == IntPtr.Zero)
            {
                DropBallReference();
                return;
            }

            hitCount = player.HitCounter;
            holeCompleted = s_ball.SucessfullyCompletedHole;
        }
        catch
        {
            DropBallReference();
            return;
        }

        // --- From here on, use ONLY cached values. No more IL2CPP access. ---

        // Cache for OnGUI
        s_holeCompleted = holeCompleted;

        // Real-time PB detection: ball is in the hole, score is final
        if (holeCompleted && !s_celebrationTriggered &&
            hitCount > 0 && !string.IsNullOrEmpty(s_courseName))
        {
            int currentPb = PersonalBestManager.GetBest(s_courseName, s_currentHole);
            if (currentPb <= 0 || hitCount < currentPb)
            {
                s_completedHole = s_currentHole;
                s_completedScore = hitCount;
                s_newPbTimer = NewPbDisplayDuration;
                s_celebrationTriggered = true;
                Plugin.Log.LogInfo(
                    $"PersonalBest: real-time PB on hole {s_currentHole}, " +
                    $"score={hitCount}, oldPB={currentPb}");
            }
        }

        // Hole transition: hit counter drops — ball teleported to next hole.
        if (hitCount < s_lastHitCount)
        {
            // Record the completed hole's score (persistence)
            if (s_lastHitCount > 0 && !string.IsNullOrEmpty(s_courseName))
            {
                PersonalBestManager.RecordHoleScore(
                    s_courseName, s_currentHole, s_lastHitCount);
                // Celebration already triggered via real-time detection above;
                // trigger here as fallback if SucessfullyCompletedHole was missed
                if (!s_celebrationTriggered)
                {
                    int existingPb = PersonalBestManager.GetBest(s_courseName, s_currentHole);
                    if (existingPb > 0 && existingPb == s_lastHitCount)
                    {
                        s_completedHole = s_currentHole;
                        s_completedScore = s_lastHitCount;
                        s_newPbTimer = NewPbDisplayDuration;
                    }
                }
            }

            s_currentHole++;
            s_currentStrokes = hitCount;
            s_lastHitCount = hitCount;
            s_holeCompleted = false;
            s_celebrationTriggered = false;
            EnterTransitionCooldown();
            return;
        }

        s_currentStrokes = hitCount;
        s_lastHitCount = hitCount;
    }

    private static void TryFindBall()
    {
        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<BallMovement> balls;
        try
        {
            balls = UnityEngine.Object.FindObjectsOfType<BallMovement>();
        }
        catch
        {
            return;
        }

        if (balls == null || balls.Count == 0)
            return;

        for (int i = 0; i < balls.Count; i++)
        {
            var ball = balls[i];
            if (ball == null) continue;

            try
            {
                var pv = ball.photonView;
                if (pv != null && pv.isMine)
                {
                    s_ball = ball;
                    s_ballPtr = ball.Pointer;
                    s_initialized = true;

                    var player = ball.Player;
                    s_lastHitCount = player != null ? player.HitCounter : 0;
                    s_currentStrokes = s_lastHitCount;

                    // Read scene name for course identification
                    string sceneName = null;
                    try
                    {
                        sceneName = SceneManagerHelper.ActiveSceneName;
                    }
                    catch { /* SceneManagerHelper not available */ }

                    if (!string.IsNullOrEmpty(sceneName) && sceneName != s_courseName)
                    {
                        s_courseName = sceneName;
                        s_currentHole = 1;
                        s_gameStatsAttempted = false;
                        s_newPbTimer = 0f;
                        Plugin.Log.LogInfo($"PersonalBest: course = '{s_courseName}'");
                    }

                    // One-time game stats read
                    if (!s_gameStatsAttempted && !string.IsNullOrEmpty(s_courseName))
                        TryReadGameStats();

                    Plugin.Log.LogInfo("PersonalBest: locked onto local player's ball");
                    return;
                }
            }
            catch
            {
                continue;
            }
        }
    }

    private static void TryReadGameStats()
    {
        s_gameStatsAttempted = true;

        try
        {
            var statsData = UnityEngine.Object.FindObjectOfType<StatsServiceData>();
            if (ReferenceEquals(statsData, null) || statsData.Pointer == IntPtr.Zero)
            {
                Plugin.Log.LogInfo("PersonalBest: StatsServiceData not found, using fallback");
                return;
            }

            var statList = statsData.m_StatListData;
            if (ReferenceEquals(statList, null) || statList.Pointer == IntPtr.Zero)
                return;

            var stats = statList.m_StatList;
            if (ReferenceEquals(stats, null))
                return;

            // Find Stat_BestHoleScore instance
            Stat_BestHoleScore bestHoleStat = null;
            for (int i = 0; i < stats.Length; i++)
            {
                var stat = stats[i];
                if (stat == null) continue;

                var cast = stat.TryCast<Stat_BestHoleScore>();
                if (cast != null)
                {
                    bestHoleStat = cast;
                    break;
                }
            }

            if (bestHoleStat == null)
            {
                Plugin.Log.LogInfo("PersonalBest: Stat_BestHoleScore not found in stat list");
                return;
            }

            // Find matching CourseData
            var courseDatas = statsData.m_OfficialCourseDatas;
            if (ReferenceEquals(courseDatas, null) || courseDatas.Pointer == IntPtr.Zero)
                return;

            CourseData matchingCourse = null;
            int courseCount = courseDatas.Count;
            for (int i = 0; i < courseCount; i++)
            {
                var cd = courseDatas[i];
                if (cd == null) continue;

                if (cd.SceneName == s_courseName)
                {
                    matchingCourse = cd;
                    break;
                }
            }

            if (matchingCourse == null)
            {
                Plugin.Log.LogInfo($"PersonalBest: no CourseData for scene '{s_courseName}'");
                return;
            }

            // Read per-hole scores
            var il2cppScores = bestHoleStat.StatListForCourse(matchingCourse);
            if (il2cppScores == null || il2cppScores.Length == 0)
                return;

            // Copy to managed array
            var scores = new int[il2cppScores.Length];
            for (int i = 0; i < il2cppScores.Length; i++)
                scores[i] = il2cppScores[i];

            PersonalBestManager.LoadGameStats(s_courseName, scores);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogInfo($"PersonalBest: game stats read failed: {ex.Message}");
        }
    }

    private static void EnterTransitionCooldown()
    {
        s_ball = null;
        s_initialized = false;
        s_transitionCooldown = TransitionCooldownDuration;
    }

    private static void DropBallReference()
    {
        s_ball = null;
        s_initialized = false;
        s_holeCompleted = false;
        s_searchCooldown = BallSearchInterval;
        s_transitionCooldown = 0f;
    }

    private void OnGUI()
    {
        // Update errors permanently fault the controller (IL2CPP safety).
        // GUI errors are recoverable — styles/textures may be invalidated
        // by scene transitions and just need recreation.
        if (s_faulted || s_guiErrorCount > 20)
            return;

        try
        {
            OnGUIInternal();
            s_guiErrorCount = 0;
        }
        catch (Exception ex)
        {
            s_guiErrorCount++;
            s_cardBgStyle = null; // Force full style recreation next frame
            if (s_guiErrorCount <= 3)
                Plugin.Log.LogWarning($"PersonalBestController.OnGUI error (will retry): {ex.Message}");
        }
    }

    private static void OnGUIInternal()
    {
        if (!PersonalBestConfig.Enabled.Value || !PersonalBestConfig.ShowHUD.Value)
            return;

        if (string.IsNullOrEmpty(s_courseName))
            return;

        EnsureStyles();

        // Always start from a known GUI.color — other OnGUI handlers
        // (game or other mods) may leave it at a non-white value.
        var originalGuiColor = GUI.color;
        GUI.color = Color.white;

        int pb = PersonalBestManager.GetBest(s_courseName, s_currentHole);
        bool showCeleb = s_newPbTimer > 0f;

        // ──────────────────────────────────────────────
        //  Main Card — bottom-left
        // ──────────────────────────────────────────────
        float cardW = 270f, cardH = 50f;
        float margin = 16f;
        float px = margin;
        float py = Screen.height - cardH - margin;
        float holeW = 58f;

        // Card background
        GUI.Box(new Rect(px, py, cardW, cardH), GUIContent.none, s_cardBgStyle);

        // Bottom highlight line (1px, subtle)
        var saved = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, 0.08f);
        GUI.Box(new Rect(px, py + cardH - 1f, cardW, 1f), GUIContent.none, s_tintStyle);
        GUI.color = saved;

        // Hole section — colored left column
        saved = GUI.color;
        GUI.color = showCeleb
            ? new Color(0.86f, 0.65f, 0.1f, 0.92f)
            : new Color(0.16f, 0.52f, 0.64f, 0.92f);
        GUI.Box(new Rect(px, py, holeW, cardH), GUIContent.none, s_tintStyle);
        GUI.color = saved;

        // Hole text
        GUI.Label(new Rect(px, py + 4f, holeW, 14f), "HOLE", s_holeLabelStyle);
        GUI.Label(new Rect(px, py + 16f, holeW, 30f), s_currentHole.ToString(), s_holeValueStyle);

        // Strokes column
        float col2x = px + holeW + 14f;
        GUI.Label(new Rect(col2x, py + 6f, 60f, 14f), "STROKES", s_headerStyle);
        GUI.Label(new Rect(col2x, py + 22f, 40f, 24f), s_currentStrokes.ToString(), s_valueStyle);

        // Best column
        float col3x = col2x + 80f;
        GUI.Label(new Rect(col3x, py + 6f, 50f, 14f), "BEST", s_headerStyle);
        string pbText = pb > 0 ? pb.ToString() : "--";
        GUI.Label(new Rect(col3x, py + 22f, 40f, 24f), pbText, s_valueStyle);

        // Diff indicator (right edge) — real-time comparison vs PB
        float diffX = col3x + 48f;
        if (pb > 0 && s_currentStrokes > 0)
        {
            int diff = s_currentStrokes - pb;
            if (diff < 0 && s_holeCompleted)
                GUI.Label(new Rect(diffX, py + 16f, 60f, 28f), "NEW PB!", s_diffTiedStyle);
            else if (diff < 0)
                GUI.Label(new Rect(diffX, py + 20f, 50f, 24f), diff.ToString(), s_diffUnderStyle);
            else if (diff > 0)
                GUI.Label(new Rect(diffX, py + 20f, 50f, 24f), $"+{diff}", s_diffOverStyle);
            else
                GUI.Label(new Rect(diffX, py + 20f, 50f, 24f), "TIED", s_diffTiedStyle);
        }
        else if (s_holeCompleted && s_currentStrokes > 0 && pb <= 0)
        {
            // First time completing this hole — it's a new PB by definition
            GUI.Label(new Rect(diffX, py + 16f, 60f, 28f), "NEW PB!", s_diffTiedStyle);
        }

        // ──────────────────────────────────────────────
        //  PB Celebration — center of screen
        // ──────────────────────────────────────────────
        if (showCeleb)
        {
            float elapsed = NewPbDisplayDuration - s_newPbTimer;

            float alpha;
            if (elapsed < 0.3f)
                alpha = elapsed / 0.3f;
            else if (s_newPbTimer < 0.6f)
                alpha = s_newPbTimer / 0.6f;
            else
                alpha = 1f;

            float slideY = (1f - Mathf.Clamp01(elapsed / 0.25f)) * 14f;

            float celebW = 320f, celebH = 60f;
            float celebX = (Screen.width - celebW) / 2f;
            float celebY = Screen.height * 0.2f - slideY;

            saved = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);

            // Banner background
            GUI.Box(new Rect(celebX, celebY, celebW, celebH), GUIContent.none, s_celebBgStyle);

            // Gold accent bars
            GUI.color = new Color(1f, 0.75f, 0.15f, alpha);
            GUI.Box(new Rect(celebX, celebY, 4f, celebH), GUIContent.none, s_tintStyle);
            GUI.Box(new Rect(celebX, celebY, celebW, 2f), GUIContent.none, s_tintStyle);
            GUI.Box(new Rect(celebX + celebW - 4f, celebY, 4f, celebH), GUIContent.none, s_tintStyle);
            GUI.Box(new Rect(celebX, celebY + celebH - 2f, celebW, 2f), GUIContent.none, s_tintStyle);

            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.Label(new Rect(celebX, celebY + 6f, celebW, 26f),
                "NEW PERSONAL BEST!", s_celebTitleStyle);
            GUI.Label(new Rect(celebX, celebY + 32f, celebW, 22f),
                $"Hole {s_completedHole}  -  {s_completedScore} strokes", s_celebDetailStyle);

            GUI.color = saved;
        }

        GUI.color = originalGuiColor;
    }

    private static void EnsureStyles()
    {
        // Recreate if styles are null or backing textures were destroyed
        if (s_cardBgStyle != null && IsTextureAlive(s_cardBgTex) && IsTextureAlive(s_whiteTex))
            return;

        // Textures
        s_cardBgTex = MakeSolidTexture(new Color(0.04f, 0.045f, 0.07f, 0.9f));
        s_whiteTex = MakeSolidTexture(Color.white);
        s_celebBgTex = MakeSolidTexture(new Color(0.06f, 0.05f, 0.03f, 0.94f));

        // Card background
        s_cardBgStyle = new GUIStyle();
        s_cardBgStyle.normal.background = s_cardBgTex;

        // Multipurpose tint rect (white texture, tinted via GUI.color)
        s_tintStyle = new GUIStyle();
        s_tintStyle.normal.background = s_whiteTex;

        // "HOLE" label
        s_holeLabelStyle = new GUIStyle(GUI.skin.label);
        s_holeLabelStyle.normal.textColor = new Color(1f, 1f, 1f, 0.65f);
        s_holeLabelStyle.fontSize = 9;
        s_holeLabelStyle.alignment = TextAnchor.UpperCenter;
        s_holeLabelStyle.fontStyle = FontStyle.Bold;

        // Hole number
        s_holeValueStyle = new GUIStyle(GUI.skin.label);
        s_holeValueStyle.normal.textColor = Color.white;
        s_holeValueStyle.fontSize = 20;
        s_holeValueStyle.alignment = TextAnchor.UpperCenter;
        s_holeValueStyle.fontStyle = FontStyle.Bold;

        // Column headers
        s_headerStyle = new GUIStyle(GUI.skin.label);
        s_headerStyle.normal.textColor = new Color(0.48f, 0.52f, 0.62f);
        s_headerStyle.fontSize = 9;
        s_headerStyle.alignment = TextAnchor.MiddleLeft;
        s_headerStyle.fontStyle = FontStyle.Bold;

        // Numeric values
        s_valueStyle = new GUIStyle(GUI.skin.label);
        s_valueStyle.normal.textColor = new Color(0.9f, 0.91f, 0.95f);
        s_valueStyle.fontSize = 16;
        s_valueStyle.alignment = TextAnchor.MiddleLeft;

        // Diff: under PB (green)
        s_diffUnderStyle = new GUIStyle(GUI.skin.label);
        s_diffUnderStyle.normal.textColor = new Color(0.25f, 0.9f, 0.42f);
        s_diffUnderStyle.fontSize = 15;
        s_diffUnderStyle.alignment = TextAnchor.MiddleLeft;
        s_diffUnderStyle.fontStyle = FontStyle.Bold;

        // Diff: over PB (red)
        s_diffOverStyle = new GUIStyle(GUI.skin.label);
        s_diffOverStyle.normal.textColor = new Color(1f, 0.33f, 0.28f);
        s_diffOverStyle.fontSize = 15;
        s_diffOverStyle.alignment = TextAnchor.MiddleLeft;
        s_diffOverStyle.fontStyle = FontStyle.Bold;

        // Diff: tied (gold)
        s_diffTiedStyle = new GUIStyle(GUI.skin.label);
        s_diffTiedStyle.normal.textColor = new Color(1f, 0.82f, 0.2f);
        s_diffTiedStyle.fontSize = 12;
        s_diffTiedStyle.alignment = TextAnchor.MiddleLeft;
        s_diffTiedStyle.fontStyle = FontStyle.Bold;

        // Celebration background
        s_celebBgStyle = new GUIStyle();
        s_celebBgStyle.normal.background = s_celebBgTex;

        // Celebration title (gold, centered)
        s_celebTitleStyle = new GUIStyle(GUI.skin.label);
        s_celebTitleStyle.normal.textColor = new Color(1f, 0.82f, 0.18f);
        s_celebTitleStyle.fontSize = 16;
        s_celebTitleStyle.alignment = TextAnchor.MiddleCenter;
        s_celebTitleStyle.fontStyle = FontStyle.Bold;

        // Celebration detail (centered)
        s_celebDetailStyle = new GUIStyle(GUI.skin.label);
        s_celebDetailStyle.normal.textColor = new Color(0.75f, 0.72f, 0.65f);
        s_celebDetailStyle.fontSize = 12;
        s_celebDetailStyle.alignment = TextAnchor.MiddleCenter;

        Plugin.Log.LogInfo("PersonalBest: GUI styles created");
    }

    private static bool IsTextureAlive(Texture2D tex)
    {
        return !ReferenceEquals(tex, null) && tex.Pointer != IntPtr.Zero;
    }

    private static Texture2D MakeSolidTexture(Color color)
    {
        var tex = new Texture2D(1, 1);
        tex.hideFlags = HideFlags.HideAndDontSave;
        tex.SetPixel(0, 0, color);
        tex.Apply();
        return tex;
    }
}
