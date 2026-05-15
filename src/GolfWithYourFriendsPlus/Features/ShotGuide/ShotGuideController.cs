using System;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace GolfWithYourFriendsPlus.Features.ShotGuide;

public class ShotGuideController : MonoBehaviour
{
    private const float BallSearchInterval = 1f;
    private const float InitialSearchDelay = 10f;
    private const float TransitionCooldownDuration = 0.5f;
    private const float NotificationDuration = 3f;

    // Ball tracking
    private static BallMovement s_ball;
    private static bool s_initialized;
    private static float s_searchCooldown = InitialSearchDelay;
    private static bool s_faulted;
    private static float s_transitionCooldown;

    // Hole tracking
    private static string s_courseName;
    private static int s_currentHole = 1;
    private static int s_lastHitCount;
    private static bool s_holeCompleted;
    private static bool s_saveTriggered;
    private static bool s_hasBall;

    // Guide visibility
    private static bool s_guideVisible = true;

    // Aim info (computed each frame)
    private static float s_distanceToHole;
    private static float s_elevationDelta;
    private static float s_relativeAngle; // degrees left(-) or right(+) of camera view
    private static bool s_hasAimInfo;
    private static Vector3 s_holeScreenPos; // screen-space position of hole
    private static bool s_holeOnScreen;

    // Power tracking
    private static float s_lastHitForce; // power used on last shot (1.0-4.0)
    private static float s_currentHitForce; // current selected power

    // Hole cup position
    private static Vector3 s_holePos;
    private static bool s_hasHolePos;
    private static int s_holePosForHole;

    // Notification
    private static string s_notifyMessage = "";
    private static float s_notifyTimer;

    // GUI
    private static int s_guiErrorCount;
    private static Texture2D s_cardBgTex;
    private static Texture2D s_whiteTex;
    private static GUIStyle s_cardBgStyle;
    private static GUIStyle s_tintStyle;
    private static GUIStyle s_headerStyle;
    private static GUIStyle s_valueStyle;
    private static GUIStyle s_notifyStyle;
    private static GUIStyle s_aimLabelStyle;
    private static GUIStyle s_aimValueStyle;
    private static GUIStyle s_arrowStyle;

    static ShotGuideController()
    {
        ClassInjector.RegisterTypeInIl2Cpp<ShotGuideController>();
    }

    public ShotGuideController(IntPtr ptr) : base(ptr) { }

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
            Plugin.Log.LogError($"ShotGuideController crashed and has been disabled: {ex}");
        }
    }

    private static void UpdateInternal()
    {
        if (!ShotGuideConfig.Enabled.Value)
            return;

        // Tick notification timer
        if (s_notifyTimer > 0f)
            s_notifyTimer -= Time.deltaTime;

        // F2: toggle guide visibility
        if (Input.GetKeyDown(KeyCode.F2))
        {
            s_guideVisible = !s_guideVisible;
            if (!s_guideVisible)
                ShotGuideManager.HideGuideLine();
            else
                TryShowGuideForCurrentHole();

            s_notifyMessage = s_guideVisible ? "Shot Guide: ON" : "Shot Guide: OFF";
            s_notifyTimer = 1.5f;
        }

        // F5: force-save current recording
        if (Input.GetKeyDown(KeyCode.F5) && !string.IsNullOrEmpty(s_courseName))
        {
            if (ShotGuideManager.ForceSaveCurrentRecording(s_courseName, s_currentHole, s_lastHitCount))
            {
                s_notifyMessage = $"Shot saved! H{s_currentHole} ({s_lastHitCount} strokes)";
                s_notifyTimer = NotificationDuration;
                TryShowGuideForCurrentHole();
            }
            else
            {
                s_notifyMessage = "No shot to save (take a shot first)";
                s_notifyTimer = 2f;
            }
        }

        // Transition cooldown
        if (s_transitionCooldown > 0f)
        {
            s_transitionCooldown -= Time.deltaTime;
            return;
        }

        // Ball not found — search for it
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

        // Read ALL IL2CPP properties in one block
        Vector3 ballPos;
        bool holeCompleted;
        int holeNumber;
        int hitCount;
        float lastHitForce = 0f;
        float currentHitForce = 0f;
        float ballSpeed = 0f;
        Vector3 camForward = Vector3.forward;
        Vector3 camPos = Vector3.zero;
        bool hasCam = false;
        string sceneName = null;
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

            hitCount = player.HitCounter;
            holeCompleted = s_ball.SucessfullyCompletedHole;
            holeNumber = s_ball.m_CurrentHoleNumber.m_Value;

            try { lastHitForce = player.LastHitForce; } catch { /* ignore */ }
            try { currentHitForce = player.HitForce; } catch { /* ignore */ }
            try { ballSpeed = s_ball.Velocity.magnitude; } catch { /* ignore */ }
            try { sceneName = SceneManagerHelper.ActiveSceneName; } catch { /* ignore */ }

            // Get camera info for relative aim direction
            try
            {
                var cam = Camera.main;
                if (!ReferenceEquals(cam, null) && cam.Pointer != IntPtr.Zero)
                {
                    var camTr = cam.transform;
                    camForward = camTr.forward;
                    camPos = camTr.position;
                    hasCam = true;
                }
            }
            catch { /* ignore */ }
        }
        catch
        {
            DropBallReference();
            return;
        }

        // --- From here on, use ONLY cached values ---

        s_hasBall = true;

        // Course detection — use scene name, fall back to "Unknown"
        if (!string.IsNullOrEmpty(sceneName) && sceneName != s_courseName)
        {
            s_courseName = sceneName;
            s_lastHitCount = 0;
            s_saveTriggered = false;
            s_hasHolePos = false;
            Plugin.Log.LogInfo($"ShotGuide: course = '{s_courseName}'");
        }
        if (string.IsNullOrEmpty(s_courseName))
            s_courseName = "Unknown";

        // Always trust the game's authoritative hole number
        if (holeNumber > 0 && holeNumber != s_currentHole)
        {
            // Hole changed — save previous hole's recording if applicable
            if (ShotGuideConfig.AutoSaveBest.Value && !s_saveTriggered &&
                s_lastHitCount > 0)
            {
                var recording = ShotGuideManager.GetCurrentRecording();
                if (recording != null)
                    ShotGuideManager.SaveShot(s_courseName, s_currentHole, s_lastHitCount, s_lastHitForce, recording);
            }

            Plugin.Log.LogInfo($"ShotGuide: hole changed {s_currentHole} -> {holeNumber}");
            s_currentHole = holeNumber;
            s_saveTriggered = false;
            s_hasHolePos = false;
            ShotGuideManager.StopRecording();
            ShotGuideManager.HideGuideLine();
        }
        // Fallback: detect hole transition by hit count drop (if holeNumber read fails)
        else if (holeNumber <= 0 && hitCount < s_lastHitCount && s_lastHitCount > 0)
        {
            s_currentHole++;
            s_saveTriggered = false;
            s_hasHolePos = false;
            ShotGuideManager.StopRecording();
            ShotGuideManager.HideGuideLine();
        }

        // Track power used
        if (lastHitForce > 0f)
            s_lastHitForce = lastHitForce;
        s_currentHitForce = currentHitForce;

        // Detect shot taken: hit count increased
        if (hitCount > s_lastHitCount)
            ShotGuideManager.StartRecording();

        s_lastHitCount = hitCount;

        // Record position while playing
        ShotGuideManager.RecordPosition(ballPos, Time.deltaTime);

        // Hole completed — save if best
        if (holeCompleted && !s_saveTriggered && hitCount > 0)
        {
            s_saveTriggered = true;
            ShotGuideManager.StopRecording();

            if (ShotGuideConfig.AutoSaveBest.Value)
            {
                var recording = ShotGuideManager.GetCurrentRecording();
                if (recording != null)
                {
                    if (ShotGuideManager.SaveShot(s_courseName, s_currentHole, hitCount, s_lastHitForce, recording))
                    {
                        s_notifyMessage = $"Shot saved! H{s_currentHole} ({hitCount} strokes)";
                        s_notifyTimer = NotificationDuration;
                    }
                }
            }
        }

        s_holeCompleted = holeCompleted;

        // ── Guide line visibility (simple: show when ball not moving fast) ──
        bool ballMoving = ballSpeed > 1.0f;
        bool shouldShow = s_guideVisible && !ballMoving && !holeCompleted;

        if (shouldShow)
        {
            // Always try to show — ShowGuideLine handles the case where
            // it's already visible (SetPositions is idempotent)
            TryShowGuideForCurrentHole();
        }
        else if (ballMoving && ShotGuideManager.IsGuideLineVisible)
        {
            ShotGuideManager.HideGuideLine();
        }

        // Compute aim info (camera-relative direction to hole)
        if (!s_hasHolePos || s_holePosForHole != s_currentHole)
            FindHoleCupPosition();

        if (s_hasHolePos && !holeCompleted)
        {
            s_distanceToHole = Vector3.Distance(ballPos, s_holePos);
            s_elevationDelta = s_holePos.y - ballPos.y;

            // Camera-relative angle: how far left/right of your view the hole is
            if (hasCam)
            {
                Vector3 toHole = s_holePos - ballPos;
                toHole.y = 0f; // flatten to horizontal
                Vector3 camFlat = camForward;
                camFlat.y = 0f;

                if (toHole.sqrMagnitude > 0.01f && camFlat.sqrMagnitude > 0.01f)
                {
                    toHole.Normalize();
                    camFlat.Normalize();
                    float angle = Vector3.SignedAngle(camFlat, toHole, Vector3.up);
                    s_relativeAngle = angle; // negative = turn left, positive = turn right
                }

                // Project hole to screen space for arrow indicator
                try
                {
                    var cam = Camera.main;
                    if (!ReferenceEquals(cam, null) && cam.Pointer != IntPtr.Zero)
                    {
                        s_holeScreenPos = cam.WorldToScreenPoint(s_holePos);
                        // WorldToScreenPoint: z > 0 means in front of camera
                        s_holeOnScreen = s_holeScreenPos.z > 0f;
                    }
                }
                catch { s_holeOnScreen = false; }
            }

            s_hasAimInfo = true;
        }
        else
        {
            s_hasAimInfo = false;
        }
    }

    private static void TryShowGuideForCurrentHole()
    {
        if (!ShotGuideConfig.ShowGuide.Value || !s_guideVisible)
            return;

        // Already showing — no need to re-call ShowGuideLine every frame
        if (ShotGuideManager.IsGuideLineVisible)
            return;

        var saved = ShotGuideManager.GetSavedShot(s_courseName, s_currentHole);
        if (saved != null)
        {
            ShotGuideManager.ShowGuideLine(saved);
            Plugin.Log.LogInfo($"ShotGuide: showing guide for '{s_courseName}' H{s_currentHole} ({saved.Length} pts)");
        }
    }

    private static void FindHoleCupPosition()
    {
        try
        {
            var flags = UnityEngine.Object.FindObjectsOfType<FlagPoint>();
            if (flags == null || flags.Count == 0) return;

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
                    Plugin.Log.LogInfo("ShotGuide: locked onto local player's ball");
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
        ShotGuideManager.StopRecording();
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
                Plugin.Log.LogWarning($"ShotGuideController.OnGUI error (will retry): {ex.Message}");
        }
    }

    private static void OnGUIInternal()
    {
        if (!ShotGuideConfig.Enabled.Value)
            return;

        if (!s_hasBall)
            return;

        EnsureStyles();

        var originalGuiColor = GUI.color;
        GUI.color = Color.white;

        // Shot Guide card — right of ShotStats card
        float pbCardW = 270f;
        float shotStatsW = 180f;
        float margin = 4f;
        float gap = 8f;
        float cardW = 210f, cardH = s_hasAimInfo ? 78f : 50f;
        float px = margin + pbCardW + gap + shotStatsW + gap;
        float py = Screen.height - cardH - margin;

        // Card background
        GUI.Box(new Rect(px, py, cardW, cardH), GUIContent.none, s_cardBgStyle);

        // Bottom highlight
        var saved = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, 0.08f);
        GUI.Box(new Rect(px, py + cardH - 1f, cardW, 1f), GUIContent.none, s_tintStyle);
        GUI.color = saved;

        // Left accent bar (green)
        saved = GUI.color;
        GUI.color = new Color(0.2f, 0.8f, 0.3f, 0.92f);
        GUI.Box(new Rect(px, py, 4f, cardH), GUIContent.none, s_tintStyle);
        GUI.color = saved;

        float innerX = px + 14f;

        // Header
        bool hasGuide = !string.IsNullOrEmpty(s_courseName) &&
                        ShotGuideManager.HasSavedShot(s_courseName, s_currentHole);
        string header = hasGuide
            ? $"SHOT GUIDE  H{s_currentHole}"
            : $"SHOT GUIDE  H{s_currentHole} (no data)";
        GUI.Label(new Rect(innerX, py + 4f, cardW - 20f, 14f), header, s_headerStyle);

        if (s_hasAimInfo)
        {
            // Row 1: Direction to hole (camera-relative) + Distance
            float row1Y = py + 20f;
            string dirText;
            float absAngle = Mathf.Abs(s_relativeAngle);
            if (absAngle < 3f)
                dirText = "AHEAD";
            else if (s_relativeAngle < 0f)
                dirText = $"<< {absAngle:F0}\u00B0 LEFT";
            else
                dirText = $"{absAngle:F0}\u00B0 RIGHT >>";

            GUI.Label(new Rect(innerX, row1Y, 120f, 16f), dirText, s_aimValueStyle);
            GUI.Label(new Rect(innerX + 125f, row1Y, 70f, 16f), $"{s_distanceToHole:F1}m", s_aimValueStyle);

            // Row 2: Power (current vs saved) + Elevation
            float row2Y = py + 38f;
            float savedPower = (!string.IsNullOrEmpty(s_courseName))
                ? ShotGuideManager.GetSavedPower(s_courseName, s_currentHole) : 0f;

            if (savedPower > 0f)
            {
                // Show: "PWR  2.3 / 2.5  ↑0.8m"  (current / saved)
                GUI.Label(new Rect(innerX, row2Y, 40f, 16f), "PWR", s_aimLabelStyle);
                string curPwr = s_currentHitForce > 0f ? $"{s_currentHitForce:F1}" : "--";
                GUI.Label(new Rect(innerX + 40f, row2Y, 100f, 16f), $"{curPwr} / {savedPower:F1}", s_aimValueStyle);
            }
            else
            {
                GUI.Label(new Rect(innerX, row2Y, 40f, 16f), "PWR", s_aimLabelStyle);
                string curPwr = s_currentHitForce > 0f ? $"{s_currentHitForce:F1}" : "--";
                GUI.Label(new Rect(innerX + 40f, row2Y, 60f, 16f), curPwr, s_aimValueStyle);
            }

            string elevText = s_elevationDelta >= 0f ? $"\u2191{s_elevationDelta:F1}m" : $"\u2193{-s_elevationDelta:F1}m";
            GUI.Label(new Rect(innerX + 150f, row2Y, 60f, 16f), elevText, s_aimValueStyle);

            // Row 3: Guide status
            float row3Y = py + 56f;
            if (hasGuide)
            {
                int strokes = ShotGuideManager.GetSavedStrokes(s_courseName, s_currentHole);
                GUI.Label(new Rect(innerX, row3Y, cardW - 20f, 16f),
                    $"Guide: {strokes} stroke{(strokes != 1 ? "s" : "")}  [F2] [F5 save]", s_aimLabelStyle);
            }
            else
            {
                GUI.Label(new Rect(innerX, row3Y, cardW - 20f, 16f),
                    "No guide  [F5 save shot]", s_aimLabelStyle);
            }
        }
        else
        {
            string status = hasGuide ? $"H{s_currentHole}: saved" : $"H{s_currentHole}: no data";
            GUI.Label(new Rect(innerX, py + 22f, cardW - 20f, 24f), status, s_valueStyle);
        }

        // On-screen hole direction arrow (drawn at screen edge pointing toward hole)
        if (s_hasAimInfo && s_guideVisible)
            DrawHoleDirectionIndicator();

        // Notification popup
        if (s_notifyTimer > 0f && !string.IsNullOrEmpty(s_notifyMessage))
        {
            float notifyW = 300f, notifyH = 36f;
            float nx = (Screen.width - notifyW) / 2f;
            float ny = Screen.height - 90f;

            float alpha = Mathf.Clamp01(s_notifyTimer / 0.5f);
            saved = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.Box(new Rect(nx, ny, notifyW, notifyH), GUIContent.none, s_cardBgStyle);

            var prevColor = GUI.color;
            GUI.color = new Color(0.2f, 0.8f, 0.3f, alpha);
            GUI.Box(new Rect(nx, ny, 4f, notifyH), GUIContent.none, s_tintStyle);
            GUI.color = prevColor;

            GUI.Label(new Rect(nx + 14f, ny + 6f, notifyW - 20f, notifyH - 12f),
                s_notifyMessage, s_notifyStyle);
            GUI.color = saved;
        }

        GUI.color = originalGuiColor;
    }

    private static void DrawHoleDirectionIndicator()
    {
        // Draw a green diamond marker at the hole's screen position (or at screen edge if off-screen)
        float screenW = Screen.width;
        float screenH = Screen.height;
        float markerSize = 16f;
        float edgePad = 40f;

        float sx, sy;

        if (s_holeOnScreen)
        {
            // WorldToScreenPoint uses bottom-left origin; GUI uses top-left
            sx = s_holeScreenPos.x;
            sy = screenH - s_holeScreenPos.y;
        }
        else
        {
            // Hole is behind camera — project to opposite edge
            sx = screenW - s_holeScreenPos.x;
            sy = screenH - (screenH - s_holeScreenPos.y);
        }

        // Clamp to screen edges with padding
        sx = Mathf.Clamp(sx, edgePad, screenW - edgePad);
        sy = Mathf.Clamp(sy, edgePad, screenH - edgePad - 100f); // avoid overlapping bottom HUD

        // Draw green diamond marker
        var saved = GUI.color;
        GUI.color = new Color(0.2f, 0.9f, 0.3f, 0.85f);

        // Diamond shape using 4 small rects rotated (approximate)
        float half = markerSize / 2f;
        GUI.Box(new Rect(sx - half, sy - 1f, markerSize, 3f), GUIContent.none, s_tintStyle);
        GUI.Box(new Rect(sx - 1f, sy - half, 3f, markerSize), GUIContent.none, s_tintStyle);
        // Corner bits for diamond feel
        GUI.Box(new Rect(sx - half * 0.7f, sy - half * 0.7f, markerSize * 0.7f, markerSize * 0.7f * 0.15f), GUIContent.none, s_tintStyle);
        GUI.Box(new Rect(sx - half * 0.7f, sy + half * 0.55f, markerSize * 0.7f, markerSize * 0.7f * 0.15f), GUIContent.none, s_tintStyle);

        // Label with distance
        GUI.Label(new Rect(sx + half + 4f, sy - 8f, 60f, 16f), $"{s_distanceToHole:F0}m", s_arrowStyle);

        GUI.color = saved;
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

        s_headerStyle = new GUIStyle(GUI.skin.label);
        s_headerStyle.normal.textColor = new Color(0.48f, 0.52f, 0.62f);
        s_headerStyle.fontSize = 9;
        s_headerStyle.alignment = TextAnchor.MiddleLeft;
        s_headerStyle.fontStyle = FontStyle.Bold;

        s_valueStyle = new GUIStyle(GUI.skin.label);
        s_valueStyle.normal.textColor = new Color(0.9f, 0.91f, 0.95f);
        s_valueStyle.fontSize = 14;
        s_valueStyle.alignment = TextAnchor.MiddleLeft;

        s_notifyStyle = new GUIStyle(GUI.skin.label);
        s_notifyStyle.normal.textColor = new Color(0.2f, 0.8f, 0.3f);
        s_notifyStyle.fontSize = 14;
        s_notifyStyle.alignment = TextAnchor.MiddleLeft;
        s_notifyStyle.fontStyle = FontStyle.Bold;

        s_aimLabelStyle = new GUIStyle(GUI.skin.label);
        s_aimLabelStyle.normal.textColor = new Color(0.48f, 0.52f, 0.62f);
        s_aimLabelStyle.fontSize = 10;
        s_aimLabelStyle.alignment = TextAnchor.MiddleLeft;
        s_aimLabelStyle.fontStyle = FontStyle.Bold;

        s_aimValueStyle = new GUIStyle(GUI.skin.label);
        s_aimValueStyle.normal.textColor = new Color(0.9f, 0.91f, 0.95f);
        s_aimValueStyle.fontSize = 12;
        s_aimValueStyle.alignment = TextAnchor.MiddleLeft;

        s_arrowStyle = new GUIStyle(GUI.skin.label);
        s_arrowStyle.normal.textColor = new Color(0.2f, 0.9f, 0.3f, 0.9f);
        s_arrowStyle.fontSize = 11;
        s_arrowStyle.fontStyle = FontStyle.Bold;
        s_arrowStyle.alignment = TextAnchor.MiddleLeft;

        Plugin.Log.LogInfo("ShotGuide: GUI styles created");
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
