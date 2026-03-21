using System;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace GolfWithYourFriendsPlus.Features.ShotStats;

public class ShotStatsController : MonoBehaviour
{
    private const float BallSearchInterval = 1f;
    private const float InitialSearchDelay = 10f;
    private const float SpeedDeadZone = 0.05f;

    // Ball tracking (same pattern as PersonalBestController)
    private static BallMovement s_ball;
    private static bool s_initialized;
    private static float s_searchCooldown = InitialSearchDelay;
    private static bool s_faulted;

    // Hole cup position (from FlagPoint, cached per hole)
    private static Vector3 s_holePos;
    private static bool s_hasHolePos;
    private static int s_holePosForHole;

    // Shot stats display values (computed from cached IL2CPP reads)
    private static float s_distanceToHole;
    private static float s_ballSpeed;
    private static int s_currentHole = 1;
    private static bool s_holeCompleted;
    private static bool s_hasBall;

    // GUI recovery
    private static int s_guiErrorCount;

    // GUI textures and styles
    private static Texture2D s_cardBgTex;
    private static Texture2D s_whiteTex;
    private static GUIStyle s_cardBgStyle;
    private static GUIStyle s_tintStyle;
    private static GUIStyle s_headerStyle;
    private static GUIStyle s_valueStyle;
    private static GUIStyle s_inHoleStyle;

    static ShotStatsController()
    {
        ClassInjector.RegisterTypeInIl2Cpp<ShotStatsController>();
    }

    public ShotStatsController(IntPtr ptr) : base(ptr) { }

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
            Plugin.Log.LogError($"ShotStatsController crashed and has been disabled: {ex}");
        }
    }

    private static void UpdateInternal()
    {
        if (!ShotStatsConfig.Enabled.Value)
            return;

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
        Vector3 ballPos;
        Vector3 velocity;
        bool holeCompleted;
        int holeNumber;
        try
        {
            var transform = s_ball.transform;
            if (ReferenceEquals(transform, null) || transform.Pointer == IntPtr.Zero)
            {
                DropBallReference();
                return;
            }

            ballPos = transform.position;

            var player = s_ball.Player;
            if (ReferenceEquals(player, null) || player.Pointer == IntPtr.Zero)
            {
                DropBallReference();
                return;
            }

            velocity = s_ball.Velocity;
            holeCompleted = s_ball.SucessfullyCompletedHole;
            holeNumber = s_ball.m_CurrentHoleNumber.m_Value;
        }
        catch
        {
            DropBallReference();
            return;
        }

        // --- From here on, use ONLY cached values. No more IL2CPP access. ---

        s_holeCompleted = holeCompleted;
        s_hasBall = true;

        // Update current hole from authoritative game state
        if (holeNumber > 0 && holeNumber != s_currentHole)
        {
            s_currentHole = holeNumber;
            s_hasHolePos = false;
        }

        // Compute display values from cached primitives
        s_ballSpeed = velocity.magnitude;
        if (s_ballSpeed < SpeedDeadZone)
            s_ballSpeed = 0f;

        // Look up hole cup position if not cached for this hole
        if (!s_hasHolePos || s_holePosForHole != s_currentHole)
            FindHoleCupPosition();

        if (s_hasHolePos)
            s_distanceToHole = Vector3.Distance(ballPos, s_holePos);
    }

    private static void FindHoleCupPosition()
    {
        try
        {
            var flags = UnityEngine.Object.FindObjectsOfType<FlagPoint>();
            if (flags == null || flags.Count == 0)
            {
                Plugin.Log.LogInfo("ShotStats: FindObjectsOfType<FlagPoint> returned 0 results");
                return;
            }

            Plugin.Log.LogInfo($"ShotStats: found {flags.Count} FlagPoint(s), looking for hole {s_currentHole}");

            // First pass: try matching by HoleNumber
            for (int i = 0; i < flags.Count; i++)
            {
                var flag = flags[i];
                if (flag == null) continue;

                try
                {
                    var holeNum = flag.HoleNumber;
                    Plugin.Log.LogInfo($"ShotStats: FlagPoint[{i}] HoleNumber.m_Value={holeNum.m_Value}");

                    if (holeNum.m_Value != s_currentHole) continue;

                    if (TryReadFlagPosition(flag, i))
                        return;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogInfo($"ShotStats: FlagPoint[{i}] HoleNumber access failed: {ex.Message}");
                }
            }

            // Fallback: use first FlagPoint with a valid position
            Plugin.Log.LogInfo("ShotStats: no HoleNumber match, trying fallback (first valid flag)");
            for (int i = 0; i < flags.Count; i++)
            {
                var flag = flags[i];
                if (flag == null) continue;

                if (TryReadFlagPosition(flag, i))
                    return;
            }

            Plugin.Log.LogInfo("ShotStats: no valid FlagPoint position found");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogInfo($"ShotStats: FindHoleCupPosition failed: {ex.Message}");
        }
    }

    private static bool TryReadFlagPosition(FlagPoint flag, int index)
    {
        try
        {
            // Try HolePosition first (precise cup location)
            var holeTr = flag.HolePosition;
            if (!ReferenceEquals(holeTr, null) && holeTr.Pointer != IntPtr.Zero)
            {
                s_holePos = holeTr.position;
                s_hasHolePos = true;
                s_holePosForHole = s_currentHole;
                Plugin.Log.LogInfo($"ShotStats: using FlagPoint[{index}].HolePosition = {s_holePos}");
                return true;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogInfo($"ShotStats: FlagPoint[{index}].HolePosition failed: {ex.Message}");
        }

        try
        {
            // Fallback: use the FlagPoint's own transform (flag is at/near the cup)
            var tr = flag.transform;
            if (!ReferenceEquals(tr, null) && tr.Pointer != IntPtr.Zero)
            {
                s_holePos = tr.position;
                s_hasHolePos = true;
                s_holePosForHole = s_currentHole;
                Plugin.Log.LogInfo($"ShotStats: using FlagPoint[{index}].transform = {s_holePos}");
                return true;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogInfo($"ShotStats: FlagPoint[{index}].transform failed: {ex.Message}");
        }

        return false;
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
                    s_initialized = true;
                    s_hasHolePos = false;

                    Plugin.Log.LogInfo("ShotStats: locked onto local player's ball");
                    return;
                }
            }
            catch
            {
                continue;
            }
        }
    }

    private static void DropBallReference()
    {
        s_ball = null;
        s_initialized = false;
        s_hasBall = false;
        s_holeCompleted = false;
        s_searchCooldown = BallSearchInterval;
    }

    private void OnGUI()
    {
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
            s_cardBgStyle = null;
            if (s_guiErrorCount <= 3)
                Plugin.Log.LogWarning($"ShotStatsController.OnGUI error (will retry): {ex.Message}");
        }
    }

    private static void OnGUIInternal()
    {
        if (!ShotStatsConfig.Enabled.Value || !ShotStatsConfig.ShowHUD.Value)
            return;

        if (!s_hasBall)
            return;

        EnsureStyles();

        var originalGuiColor = GUI.color;
        GUI.color = Color.white;

        // ──────────────────────────────────────────────
        //  Shot Stats Card — to the right of PB card
        // ──────────────────────────────────────────────
        float pbCardW = 270f;
        float margin = 16f;
        float gap = 8f;
        float cardW = 180f, cardH = 50f;
        float px = margin + pbCardW + gap;
        float py = Screen.height - cardH - margin;

        // Card background
        GUI.Box(new Rect(px, py, cardW, cardH), GUIContent.none, s_cardBgStyle);

        // Bottom highlight line (1px, subtle)
        var saved = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, 0.08f);
        GUI.Box(new Rect(px, py + cardH - 1f, cardW, 1f), GUIContent.none, s_tintStyle);
        GUI.color = saved;

        // Left accent bar (teal, matches PB)
        saved = GUI.color;
        GUI.color = new Color(0.16f, 0.52f, 0.64f, 0.92f);
        GUI.Box(new Rect(px, py, 4f, cardH), GUIContent.none, s_tintStyle);
        GUI.color = saved;

        float innerX = px + 14f;

        // Column 1: Distance
        float col1x = innerX;
        GUI.Label(new Rect(col1x, py + 6f, 80f, 14f), "DISTANCE", s_headerStyle);
        if (s_holeCompleted)
        {
            GUI.Label(new Rect(col1x, py + 22f, 80f, 24f), "IN HOLE", s_inHoleStyle);
        }
        else
        {
            string distText = $"{s_distanceToHole:F1}m";
            GUI.Label(new Rect(col1x, py + 22f, 80f, 24f), distText, s_valueStyle);
        }

        // Column 2: Speed
        float col2x = col1x + 86f;
        GUI.Label(new Rect(col2x, py + 6f, 80f, 14f), "SPEED", s_headerStyle);
        string speedText = $"{s_ballSpeed:F1} m/s";
        GUI.Label(new Rect(col2x, py + 22f, 80f, 24f), speedText, s_valueStyle);

        GUI.color = originalGuiColor;
    }

    private static void EnsureStyles()
    {
        if (s_cardBgStyle != null && IsTextureAlive(s_cardBgTex) && IsTextureAlive(s_whiteTex))
            return;

        s_cardBgTex = MakeSolidTexture(new Color(0.04f, 0.045f, 0.07f, 0.9f));
        s_whiteTex = MakeSolidTexture(Color.white);

        s_cardBgStyle = new GUIStyle();
        s_cardBgStyle.normal.background = s_cardBgTex;

        s_tintStyle = new GUIStyle();
        s_tintStyle.normal.background = s_whiteTex;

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

        // "IN HOLE" label (gold)
        s_inHoleStyle = new GUIStyle(GUI.skin.label);
        s_inHoleStyle.normal.textColor = new Color(1f, 0.82f, 0.2f);
        s_inHoleStyle.fontSize = 16;
        s_inHoleStyle.alignment = TextAnchor.MiddleLeft;
        s_inHoleStyle.fontStyle = FontStyle.Bold;

        Plugin.Log.LogInfo("ShotStats: GUI styles created");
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
