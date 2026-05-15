using System;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace GolfWithYourFriendsPlus.Features.PlayerStats;

public class PlayerStatsController : MonoBehaviour
{
    private const float InitialSearchDelay = 10f;
    private const float UpdateInterval = 0.5f;
    private const int MaxPlayers = 12;
    private const float SpeedDeadZone = 0.05f;

    // Per-player cached data (fixed-size static arrays)
    private static readonly string[] s_names = new string[MaxPlayers];
    private static readonly int[] s_strokes = new int[MaxPlayers];
    private static readonly float[] s_speeds = new float[MaxPlayers];
    private static readonly float[] s_distances = new float[MaxPlayers];
    private static readonly bool[] s_inHole = new bool[MaxPlayers];
    private static readonly bool[] s_isLocal = new bool[MaxPlayers];
    private static readonly float[] s_colorR = new float[MaxPlayers];
    private static readonly float[] s_colorG = new float[MaxPlayers];
    private static readonly float[] s_colorB = new float[MaxPlayers];
    private static int s_playerCount;

    // Timing
    private static float s_updateCooldown = InitialSearchDelay;
    private static bool s_faulted;
    private static bool s_hudVisible = true;

    // Hole position (for distance calculation)
    private static Vector3 s_holePos;
    private static bool s_hasHolePos;
    private static int s_holePosForHole;
    private static int s_currentHole = 1;

    // GUI
    private static int s_guiErrorCount;
    private static Texture2D s_cardBgTex;
    private static Texture2D s_rowAltTex;
    private static Texture2D s_rowHighlightTex;
    private static Texture2D s_whiteTex;
    private static GUIStyle s_cardBgStyle;
    private static GUIStyle s_rowAltStyle;
    private static GUIStyle s_rowHighlightStyle;
    private static GUIStyle s_tintStyle;
    private static GUIStyle s_titleStyle;
    private static GUIStyle s_headerStyle;
    private static GUIStyle s_nameStyle;
    private static GUIStyle s_valueStyle;
    private static GUIStyle s_inHoleStyle;

    static PlayerStatsController()
    {
        ClassInjector.RegisterTypeInIl2Cpp<PlayerStatsController>();
    }

    public PlayerStatsController(IntPtr ptr) : base(ptr) { }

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
            Plugin.Log.LogError($"PlayerStatsController crashed and has been disabled: {ex}");
        }
    }

    private static void UpdateInternal()
    {
        if (!PlayerStatsConfig.Enabled.Value)
            return;

        // F3: toggle HUD
        if (Input.GetKeyDown(KeyCode.F3))
            s_hudVisible = !s_hudVisible;

        s_updateCooldown -= Time.deltaTime;
        if (s_updateCooldown > 0f)
            return;

        s_updateCooldown = UpdateInterval;
        RefreshAllPlayers();
    }

    private static void RefreshAllPlayers()
    {
        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<BallMovement> balls;
        try
        {
            balls = UnityEngine.Object.FindObjectsOfType<BallMovement>();
        }
        catch
        {
            s_playerCount = 0;
            return;
        }

        if (balls == null || balls.Count == 0)
        {
            s_playerCount = 0;
            return;
        }

        int count = 0;

        for (int i = 0; i < balls.Count && count < MaxPlayers; i++)
        {
            var ball = balls[i];
            if (ball == null) continue;

            try
            {
                var transform = ball.transform;
                if (ReferenceEquals(transform, null) || transform.Pointer == IntPtr.Zero)
                    continue;

                var player = ball.Player;
                if (ReferenceEquals(player, null) || player.Pointer == IntPtr.Zero)
                    continue;

                Vector3 ballPos = transform.position;
                string displayName = player.DisplayName ?? "???";
                int hitCounter = player.HitCounter;
                bool inHole = player.InHole;
                bool isLocal = player.IsLocal;
                Color colour;
                try { colour = player.Colour; }
                catch { colour = Color.white; }

                Vector3 velocity;
                try { velocity = ball.Velocity; }
                catch { velocity = Vector3.zero; }

                int holeNumber;
                try { holeNumber = ball.m_CurrentHoleNumber.m_Value; }
                catch { holeNumber = 0; }

                // Update current hole from any ball (they should all be on the same hole)
                if (holeNumber > 0 && holeNumber != s_currentHole)
                {
                    s_currentHole = holeNumber;
                    s_hasHolePos = false;
                }

                // Cache all data
                s_names[count] = displayName;
                s_strokes[count] = hitCounter;
                s_inHole[count] = inHole;
                s_isLocal[count] = isLocal;
                s_colorR[count] = colour.r;
                s_colorG[count] = colour.g;
                s_colorB[count] = colour.b;

                float speed = velocity.magnitude;
                s_speeds[count] = speed < SpeedDeadZone ? 0f : speed;

                // Distance to hole
                if (!s_hasHolePos || s_holePosForHole != s_currentHole)
                    FindHoleCupPosition();

                s_distances[count] = s_hasHolePos ? Vector3.Distance(ballPos, s_holePos) : 0f;

                count++;
            }
            catch
            {
                continue;
            }
        }

        s_playerCount = count;
    }

    private static void FindHoleCupPosition()
    {
        try
        {
            var flags = UnityEngine.Object.FindObjectsOfType<FlagPoint>();
            if (flags == null || flags.Count == 0)
                return;

            for (int i = 0; i < flags.Count; i++)
            {
                var flag = flags[i];
                if (flag == null) continue;

                try
                {
                    if (flag.HoleNumber.m_Value != s_currentHole) continue;

                    var holeTr = flag.HolePosition;
                    if (!ReferenceEquals(holeTr, null) && holeTr.Pointer != IntPtr.Zero)
                    {
                        s_holePos = holeTr.position;
                        s_hasHolePos = true;
                        s_holePosForHole = s_currentHole;
                        return;
                    }

                    var tr = flag.transform;
                    if (!ReferenceEquals(tr, null) && tr.Pointer != IntPtr.Zero)
                    {
                        s_holePos = tr.position;
                        s_hasHolePos = true;
                        s_holePosForHole = s_currentHole;
                        return;
                    }
                }
                catch { continue; }
            }
        }
        catch { /* ignore */ }
    }

    // ── GUI ────────────────────────────────────────────────────────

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
                Plugin.Log.LogWarning($"PlayerStatsController.OnGUI error (will retry): {ex.Message}");
        }
    }

    private static void OnGUIInternal()
    {
        if (!PlayerStatsConfig.Enabled.Value || !PlayerStatsConfig.ShowHUD.Value || !s_hudVisible)
            return;

        if (s_playerCount == 0)
            return;

        EnsureStyles();

        var originalGuiColor = GUI.color;
        GUI.color = Color.white;

        // Table at top-right
        float margin = 16f;
        float cardW = 340f;
        float headerH = 30f;
        float rowH = 22f;
        float cardH = headerH + 20f + (rowH * s_playerCount) + 8f;
        float px = Screen.width - cardW - margin;
        float py = margin;

        // Card background
        GUI.Box(new Rect(px, py, cardW, cardH), GUIContent.none, s_cardBgStyle);

        // Top accent bar (teal)
        var saved = GUI.color;
        GUI.color = new Color(0.16f, 0.52f, 0.64f, 0.92f);
        GUI.Box(new Rect(px, py, cardW, 3f), GUIContent.none, s_tintStyle);
        GUI.color = saved;

        // Title
        GUI.Label(new Rect(px + 12f, py + 6f, cardW - 24f, 20f), "ALL PLAYERS", s_titleStyle);

        // Column headers
        float colY = py + headerH;
        float nameX = px + 22f;
        float strokesX = px + 160f;
        float distX = px + 220f;
        float speedX = px + 284f;

        GUI.Label(new Rect(nameX, colY, 130f, 16f), "NAME", s_headerStyle);
        GUI.Label(new Rect(strokesX, colY, 50f, 16f), "STRK", s_headerStyle);
        GUI.Label(new Rect(distX, colY, 60f, 16f), "DIST", s_headerStyle);
        GUI.Label(new Rect(speedX, colY, 50f, 16f), "SPD", s_headerStyle);

        // Player rows
        float rowY = colY + 18f;
        for (int i = 0; i < s_playerCount; i++)
        {
            float ry = rowY + (rowH * i);

            // Row background
            if (s_isLocal[i])
                GUI.Box(new Rect(px + 2f, ry, cardW - 4f, rowH), GUIContent.none, s_rowHighlightStyle);
            else if (i % 2 == 1)
                GUI.Box(new Rect(px + 2f, ry, cardW - 4f, rowH), GUIContent.none, s_rowAltStyle);

            // Color dot
            saved = GUI.color;
            GUI.color = new Color(s_colorR[i], s_colorG[i], s_colorB[i], 1f);
            GUI.Box(new Rect(px + 10f, ry + 6f, 8f, 8f), GUIContent.none, s_tintStyle);
            GUI.color = saved;

            // Name (truncate if needed)
            string name = s_names[i];
            if (name.Length > 14)
                name = name.Substring(0, 13) + "..";
            GUI.Label(new Rect(nameX, ry + 1f, 130f, rowH), name, s_nameStyle);

            // Strokes
            GUI.Label(new Rect(strokesX, ry + 1f, 50f, rowH),
                s_strokes[i].ToString(), s_valueStyle);

            if (s_inHole[i])
            {
                // Show "IN HOLE" spanning dist+speed columns
                GUI.Label(new Rect(distX, ry + 1f, 100f, rowH), "IN HOLE", s_inHoleStyle);
            }
            else
            {
                // Distance
                GUI.Label(new Rect(distX, ry + 1f, 60f, rowH),
                    s_hasHolePos ? $"{s_distances[i]:F1}" : "-", s_valueStyle);

                // Speed
                GUI.Label(new Rect(speedX, ry + 1f, 50f, rowH),
                    $"{s_speeds[i]:F1}", s_valueStyle);
            }
        }

        GUI.color = originalGuiColor;
    }

    private static void EnsureStyles()
    {
        if (s_cardBgStyle != null && IsTextureAlive(s_cardBgTex) &&
            IsTextureAlive(s_whiteTex) && IsTextureAlive(s_rowAltTex))
            return;

        s_cardBgTex = MakeSolidTexture(new Color(0.04f, 0.045f, 0.07f, 0.92f));
        s_whiteTex = MakeSolidTexture(Color.white);
        s_rowAltTex = MakeSolidTexture(new Color(1f, 1f, 1f, 0.03f));
        s_rowHighlightTex = MakeSolidTexture(new Color(0.16f, 0.52f, 0.64f, 0.12f));

        s_cardBgStyle = new GUIStyle();
        s_cardBgStyle.normal.background = s_cardBgTex;

        s_tintStyle = new GUIStyle();
        s_tintStyle.normal.background = s_whiteTex;

        s_rowAltStyle = new GUIStyle();
        s_rowAltStyle.normal.background = s_rowAltTex;

        s_rowHighlightStyle = new GUIStyle();
        s_rowHighlightStyle.normal.background = s_rowHighlightTex;

        s_titleStyle = new GUIStyle(GUI.skin.label);
        s_titleStyle.normal.textColor = new Color(0.9f, 0.91f, 0.95f);
        s_titleStyle.fontSize = 12;
        s_titleStyle.fontStyle = FontStyle.Bold;
        s_titleStyle.alignment = TextAnchor.MiddleLeft;

        s_headerStyle = new GUIStyle(GUI.skin.label);
        s_headerStyle.normal.textColor = new Color(0.48f, 0.52f, 0.62f);
        s_headerStyle.fontSize = 9;
        s_headerStyle.alignment = TextAnchor.MiddleLeft;
        s_headerStyle.fontStyle = FontStyle.Bold;

        s_nameStyle = new GUIStyle(GUI.skin.label);
        s_nameStyle.normal.textColor = new Color(0.85f, 0.86f, 0.9f);
        s_nameStyle.fontSize = 11;
        s_nameStyle.alignment = TextAnchor.MiddleLeft;

        s_valueStyle = new GUIStyle(GUI.skin.label);
        s_valueStyle.normal.textColor = new Color(0.9f, 0.91f, 0.95f);
        s_valueStyle.fontSize = 11;
        s_valueStyle.alignment = TextAnchor.MiddleLeft;

        s_inHoleStyle = new GUIStyle(GUI.skin.label);
        s_inHoleStyle.normal.textColor = new Color(1f, 0.82f, 0.2f);
        s_inHoleStyle.fontSize = 11;
        s_inHoleStyle.alignment = TextAnchor.MiddleLeft;
        s_inHoleStyle.fontStyle = FontStyle.Bold;

        Plugin.Log.LogInfo("PlayerStats: GUI styles created");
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
