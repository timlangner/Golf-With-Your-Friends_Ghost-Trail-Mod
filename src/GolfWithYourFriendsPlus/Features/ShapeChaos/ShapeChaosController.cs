using System;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace GolfWithYourFriendsPlus.Features.ShapeChaos;

public class ShapeChaosController : MonoBehaviour
{
    private const float BallSearchInterval = 1f;
    private const float InitialSearchDelay = 10f;
    private const int MaxShapes = 10;
    private const int MaxPlayers = 12;
    private const float NotificationDuration = 3f;

    private static BallMovement s_ball;
    private static bool s_initialized;
    private static float s_searchCooldown = InitialSearchDelay;
    private static bool s_faulted;
    private static float s_cooldownTimer;

    private static string s_statusMessage = "";
    private static float s_statusTimer;

    private static int s_guiErrorCount;
    private static Texture2D s_cardBgTex;
    private static Texture2D s_whiteTex;
    private static GUIStyle s_cardBgStyle;
    private static GUIStyle s_tintStyle;
    private static GUIStyle s_statusStyle;
    private static GUIStyle s_cooldownStyle;

    private static readonly System.Random s_rng = new();

    static ShapeChaosController()
    {
        ClassInjector.RegisterTypeInIl2Cpp<ShapeChaosController>();
    }

    public ShapeChaosController(IntPtr ptr) : base(ptr) { }

    private void Update()
    {
        if (s_faulted) return;

        try { UpdateInternal(); }
        catch (Exception ex)
        {
            s_faulted = true;
            Plugin.Log.LogError($"ShapeChaosController crashed and has been disabled: {ex}");
        }
    }

    private static void UpdateInternal()
    {
        if (!ShapeChaosConfig.Enabled.Value) return;

        if (s_cooldownTimer > 0f) s_cooldownTimer -= Time.deltaTime;
        if (s_statusTimer > 0f) s_statusTimer -= Time.deltaTime;

        if (!s_initialized || ReferenceEquals(s_ball, null) || s_ball.Pointer == IntPtr.Zero)
        {
            if (s_initialized) DropBallReference();
            s_searchCooldown -= Time.deltaTime;
            if (s_searchCooldown > 0f) return;
            s_searchCooldown = BallSearchInterval;
            TryFindBall();
            return;
        }

        if (Input.GetKeyDown(KeyCode.F8))
        {
            if (s_cooldownTimer > 0f)
            {
                s_statusMessage = $"Cooldown: {s_cooldownTimer:F1}s";
                s_statusTimer = 1.5f;
            }
            else
            {
                ActivateShapeChaos();
            }
        }
    }

    private static void ActivateShapeChaos()
    {
        try
        {
            // Get the NetworkBallSync's PhotonView — we need to call RPC on it
            var ballSync = s_ball.BallSync;
            if (ReferenceEquals(ballSync, null) || ballSync.Pointer == IntPtr.Zero)
            {
                s_statusMessage = "No BallSync found";
                s_statusTimer = 2f;
                return;
            }

            // Get the PhotonView from NetworkBallSync (this is the view RPCs are sent on)
            PhotonView syncPv;
            try
            {
                syncPv = ballSync.m_PhotonView;
                if (ReferenceEquals(syncPv, null) || syncPv.Pointer == IntPtr.Zero)
                    syncPv = s_ball.photonView;
            }
            catch
            {
                syncPv = s_ball.photonView;
            }

            if (ReferenceEquals(syncPv, null) || syncPv.Pointer == IntPtr.Zero)
            {
                s_statusMessage = "No PhotonView";
                s_statusTimer = 2f;
                return;
            }

            // Find all OTHER players' photon IDs
            var allBalls = UnityEngine.Object.FindObjectsOfType<BallMovement>();
            if (allBalls == null || allBalls.Count <= 1)
            {
                s_statusMessage = "No other players";
                s_statusTimer = 2f;
                return;
            }

            int[] tempIds = new int[MaxPlayers];
            byte[] tempShapes = new byte[MaxPlayers];
            byte[] tempSizes = new byte[MaxPlayers];
            int otherCount = 0;
            int configShape = ShapeChaosConfig.ForcedShapeIndex.Value;

            for (int i = 0; i < allBalls.Count && otherCount < MaxPlayers; i++)
            {
                var otherBall = allBalls[i];
                if (otherBall == null) continue;

                try
                {
                    var otherPv = otherBall.photonView;
                    if (otherPv == null || otherPv.isMine) continue;

                    var otherPlayer = otherBall.Player;
                    if (ReferenceEquals(otherPlayer, null) || otherPlayer.Pointer == IntPtr.Zero) continue;

                    var photonPlayer = otherPlayer.PhotonPlayer;
                    if (ReferenceEquals(photonPlayer, null) || photonPlayer.Pointer == IntPtr.Zero) continue;

                    int pid = photonPlayer.ID;
                    tempIds[otherCount] = pid;
                    tempShapes[otherCount] = (byte)(configShape >= 0 && configShape < MaxShapes
                        ? configShape
                        : s_rng.Next(1, MaxShapes));
                    tempSizes[otherCount] = 0;
                    otherCount++;

                    Plugin.Log.LogInfo($"ShapeChaos: target player ID={pid}, shape={tempShapes[otherCount - 1]}");
                }
                catch { continue; }
            }

            if (otherCount == 0)
            {
                s_statusMessage = "No other players found";
                s_statusTimer = 2f;
                return;
            }

            byte turns = (byte)Math.Clamp(ShapeChaosConfig.TurnsDuration.Value, 1, 255);

            // Build right-sized IL2CPP arrays
            var il2cppIds = new Il2CppStructArray<int>(otherCount);
            var il2cppShapes = new Il2CppStructArray<byte>(otherCount);
            var il2cppSizes = new Il2CppStructArray<byte>(otherCount);
            for (int i = 0; i < otherCount; i++)
            {
                il2cppIds[i] = tempIds[i];
                il2cppShapes[i] = tempShapes[i];
                il2cppSizes[i] = tempSizes[i];
            }

            // Approach: Call SetForced on EACH other player's NetworkBallSync
            // using THEIR PhotonView. Each player's BallSync handles their own shape.
            // We pass all player IDs to each call so the RPC processes correctly.
            bool success = false;
            int affected = 0;

            // First try: call SetForced on each other player's BallSync individually
            for (int j = 0; j < allBalls.Count; j++)
            {
                var ob = allBalls[j];
                if (ob == null) continue;
                try
                {
                    var obPv = ob.photonView;
                    if (obPv == null || obPv.isMine) continue;
                    var obSync = ob.BallSync;
                    if (ReferenceEquals(obSync, null) || obSync.Pointer == IntPtr.Zero) continue;

                    obSync.SetForced(il2cppIds, il2cppShapes, il2cppSizes, turns);
                    affected++;
                    Plugin.Log.LogInfo($"ShapeChaos: called SetForced on other player's BallSync");
                }
                catch (Exception exOther)
                {
                    Plugin.Log.LogWarning($"ShapeChaos: SetForced on other's BallSync failed: {exOther.Message}");
                }
            }

            if (affected > 0)
            {
                success = true;
                Plugin.Log.LogInfo($"ShapeChaos: called SetForced on {affected} other BallSyncs");
            }

            // Fallback: call on our own BallSync (the original approach)
            if (!success)
            {
                try
                {
                    Plugin.Log.LogInfo("ShapeChaos: trying SetForced on OWN BallSync...");
                    ballSync.SetForced(il2cppIds, il2cppShapes, il2cppSizes, turns);
                    success = true;
                }
                catch (Exception ex2)
                {
                    Plugin.Log.LogWarning($"ShapeChaos: own BallSync SetForced failed: {ex2.Message}");
                }
            }

            if (success)
            {
                s_cooldownTimer = ShapeChaosConfig.CooldownSeconds.Value;
                s_statusMessage = $"Shape Chaos! {otherCount} player(s) for {turns} turns";
                s_statusTimer = NotificationDuration;
            }
            else
            {
                s_statusMessage = "All approaches failed - check log";
                s_statusTimer = NotificationDuration;
            }
        }
        catch (Exception ex)
        {
            s_statusMessage = $"Failed: {ex.Message}";
            s_statusTimer = NotificationDuration;
            Plugin.Log.LogError($"ShapeChaos: activation failed: {ex}");
        }
    }

    private static void TryFindBall()
    {
        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<BallMovement> balls;
        try { balls = UnityEngine.Object.FindObjectsOfType<BallMovement>(); }
        catch { return; }

        if (balls == null || balls.Count == 0) return;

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
                    Plugin.Log.LogInfo("ShapeChaos: locked onto local player's ball");
                    return;
                }
            }
            catch { continue; }
        }
    }

    private static void DropBallReference()
    {
        s_ball = null;
        s_initialized = false;
        s_searchCooldown = BallSearchInterval;
    }

    private void OnGUI()
    {
        if (s_faulted || s_guiErrorCount > 20) return;
        try { OnGUIInternal(); s_guiErrorCount = 0; }
        catch (Exception ex)
        {
            s_guiErrorCount++;
            s_cardBgStyle = null;
            if (s_guiErrorCount <= 3)
                Plugin.Log.LogWarning($"ShapeChaosController.OnGUI error: {ex.Message}");
        }
    }

    private static void OnGUIInternal()
    {
        if (!ShapeChaosConfig.Enabled.Value) return;

        bool showCooldown = s_cooldownTimer > 0f;
        bool showNotify = s_statusTimer > 0f && !string.IsNullOrEmpty(s_statusMessage);
        if (!showCooldown && !showNotify) return;

        EnsureStyles();
        var originalGuiColor = GUI.color;
        GUI.color = Color.white;

        float notifyW = 320f, notifyH = 36f;
        float nx = (Screen.width - notifyW) / 2f;
        float ny = Screen.height - 140f;

        if (showNotify)
        {
            float alpha = Mathf.Clamp01(s_statusTimer / 0.5f);
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.Box(new Rect(nx, ny, notifyW, notifyH), GUIContent.none, s_cardBgStyle);
            var prev = GUI.color;
            GUI.color = new Color(0.7f, 0.3f, 0.9f, alpha);
            GUI.Box(new Rect(nx, ny, 4f, notifyH), GUIContent.none, s_tintStyle);
            GUI.color = prev;
            GUI.Label(new Rect(nx + 14f, ny + 6f, notifyW - 20f, notifyH - 12f), s_statusMessage, s_statusStyle);
        }
        else if (showCooldown)
        {
            float cdW = 200f;
            float cdX = (Screen.width - cdW) / 2f;
            GUI.color = new Color(1f, 1f, 1f, 0.6f);
            GUI.Box(new Rect(cdX, ny, cdW, notifyH), GUIContent.none, s_cardBgStyle);
            var prev = GUI.color;
            GUI.color = new Color(0.7f, 0.3f, 0.9f, 0.6f);
            GUI.Box(new Rect(cdX, ny, 4f, notifyH), GUIContent.none, s_tintStyle);
            GUI.color = prev;
            GUI.Label(new Rect(cdX + 14f, ny + 6f, cdW - 20f, notifyH - 12f),
                $"F8 Cooldown: {s_cooldownTimer:F1}s", s_cooldownStyle);
        }

        GUI.color = originalGuiColor;
    }

    private static void EnsureStyles()
    {
        if (s_cardBgStyle != null && IsTextureAlive(s_cardBgTex) && IsTextureAlive(s_whiteTex)) return;

        s_cardBgTex = MakeSolidTexture(new Color(0.04f, 0.045f, 0.07f, 0.9f));
        s_whiteTex = MakeSolidTexture(Color.white);

        s_cardBgStyle = new GUIStyle { normal = { background = s_cardBgTex } };
        s_tintStyle = new GUIStyle { normal = { background = s_whiteTex } };

        s_statusStyle = new GUIStyle(GUI.skin.label)
        {
            normal = { textColor = new Color(0.7f, 0.3f, 0.9f) },
            fontSize = 14, alignment = TextAnchor.MiddleLeft, fontStyle = FontStyle.Bold
        };
        s_cooldownStyle = new GUIStyle(GUI.skin.label)
        {
            normal = { textColor = new Color(0.6f, 0.6f, 0.7f) },
            fontSize = 12, alignment = TextAnchor.MiddleLeft
        };
    }

    private static bool IsTextureAlive(Texture2D tex) =>
        !ReferenceEquals(tex, null) && tex.Pointer != IntPtr.Zero;

    private static Texture2D MakeSolidTexture(Color color)
    {
        var tex = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
        tex.SetPixel(0, 0, color);
        tex.Apply();
        return tex;
    }
}
