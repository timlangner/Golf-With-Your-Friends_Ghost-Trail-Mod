using System;
using System.IO;
using BepInEx;

namespace GolfWithYourFriendsPlus.Features.Reconnect;

public static class ReconnectManager
{
    public enum ReconnectState
    {
        Idle,
        Monitoring,
        PromptReconnect,
        Reconnecting,
        WaitingRetry,
        WaitingForMaster,
        Rejoining,
        Success,
        Failed
    }

    public enum ReconnectAction { None, ReconnectAndRejoin, Reconnect, ReJoinRoom }

    // --- State ---
    private static ReconnectState s_state = ReconnectState.Idle;
    private static string s_cachedRoomName;
    private static int s_retryCount;
    private static float s_retryTimer;
    private static string s_statusMessage = "";
    private static float s_successTimer;
    private static bool s_isCrashRecovery;
    private static ReconnectAction s_pendingAction = ReconnectAction.None;
    private static float s_timeout;
    private static float s_cacheWriteTimer;

    // --- Constants ---
    private const float CacheWriteInterval = 5f;
    private const float TimeoutSeconds = 15f;
    private const float SuccessDisplaySeconds = 2f;

    // --- Public accessors ---
    public static ReconnectState CurrentState => s_state;
    public static string StatusMessage => s_statusMessage;
    public static string CachedRoomName => s_cachedRoomName;

    private static string CacheFilePath =>
        Path.Combine(Paths.ConfigPath, "gwyf_reconnect_session.txt");

    public static void Init()
    {
        LoadCrashRecoveryCache();
    }

    public static void Update(float deltaTime, bool connected, bool inRoom, string roomName)
    {
        switch (s_state)
        {
            case ReconnectState.Idle:
                if (connected && inRoom && !string.IsNullOrEmpty(roomName))
                {
                    s_state = ReconnectState.Monitoring;
                    s_cachedRoomName = roomName;
                    s_cacheWriteTimer = 0f;
                    SaveCache();
                    Plugin.Log.LogInfo($"Reconnect: monitoring room '{roomName}'");
                }
                break;

            case ReconnectState.Monitoring:
                if (connected && inRoom)
                {
                    if (!string.IsNullOrEmpty(roomName))
                        s_cachedRoomName = roomName;
                    s_cacheWriteTimer += deltaTime;
                    if (s_cacheWriteTimer >= CacheWriteInterval)
                    {
                        s_cacheWriteTimer = 0f;
                        SaveCache();
                    }
                }
                else if (!connected)
                {
                    // Lost connection — prompt reconnect
                    s_state = ReconnectState.PromptReconnect;
                    s_isCrashRecovery = false;
                    s_statusMessage = "Connection lost. Reconnect to game?";
                    Plugin.Log.LogWarning(
                        $"Reconnect: lost connection to room '{s_cachedRoomName}'");
                }
                else if (connected && !inRoom)
                {
                    // Left room but still connected — intentional leave
                    s_state = ReconnectState.Idle;
                    ClearCache();
                    Plugin.Log.LogInfo("Reconnect: left room intentionally");
                }
                break;

            case ReconnectState.PromptReconnect:
                // Waiting for user input via OnUserReconnect() or OnUserCancel()
                break;

            case ReconnectState.Reconnecting:
                s_timeout -= deltaTime;
                if (inRoom)
                {
                    TransitionToSuccess();
                }
                else if (connected && s_timeout < TimeoutSeconds - 3f)
                {
                    // Connected to server but room rejoin failed —
                    // fall back to ReJoinRoom directly
                    Plugin.Log.LogInfo(
                        "Reconnect: connected but not in room, trying ReJoinRoom");
                    s_pendingAction = ReconnectAction.ReJoinRoom;
                    s_state = ReconnectState.Rejoining;
                    s_timeout = TimeoutSeconds;
                    s_statusMessage = "Rejoining room...";
                }
                else if (s_timeout <= 0f)
                {
                    TransitionToWaitingRetry();
                }
                break;

            case ReconnectState.WaitingRetry:
                s_retryTimer -= deltaTime;
                var remaining = Math.Max(0, (int)Math.Ceiling(s_retryTimer));
                s_statusMessage = $"Retrying in {remaining}s... " +
                    $"(attempt {s_retryCount}/{ReconnectConfig.MaxRetries.Value})";
                if (s_retryTimer <= 0f)
                {
                    if (s_retryCount < ReconnectConfig.MaxRetries.Value)
                        StartReconnectAttempt();
                    else
                    {
                        s_state = ReconnectState.Failed;
                        s_statusMessage = "Reconnection failed.";
                        Plugin.Log.LogWarning("Reconnect: all retries exhausted");
                    }
                }
                break;

            case ReconnectState.WaitingForMaster:
                s_timeout -= deltaTime;
                if (inRoom)
                {
                    TransitionToSuccess();
                }
                else if (connected)
                {
                    // Connected to master — rejoin room
                    s_pendingAction = ReconnectAction.ReJoinRoom;
                    s_state = ReconnectState.Rejoining;
                    s_timeout = TimeoutSeconds;
                    s_statusMessage = "Rejoining room...";
                }
                else if (s_timeout <= 0f)
                {
                    TransitionToWaitingRetry();
                }
                break;

            case ReconnectState.Rejoining:
                s_timeout -= deltaTime;
                if (inRoom)
                    TransitionToSuccess();
                else if (s_timeout <= 0f)
                {
                    s_state = ReconnectState.Failed;
                    s_statusMessage = "Reconnection failed — room join timed out.";
                    Plugin.Log.LogWarning("Reconnect: rejoin timed out");
                }
                break;

            case ReconnectState.Success:
                s_successTimer -= deltaTime;
                if (s_successTimer <= 0f)
                {
                    s_state = ReconnectState.Monitoring;
                    s_statusMessage = "";
                    s_cacheWriteTimer = 0f;
                }
                break;

            case ReconnectState.Failed:
                // Waiting for user input via OnUserRetry() or OnUserCancel()
                break;
        }
    }

    public static ReconnectAction ConsumePendingAction()
    {
        var action = s_pendingAction;
        s_pendingAction = ReconnectAction.None;
        return action;
    }

    public static void OnActionResult(bool success)
    {
        if (!success)
        {
            Plugin.Log.LogWarning("Reconnect: Photon API call returned false");
            TransitionToWaitingRetry();
        }
    }

    public static void OnUserReconnect()
    {
        if (s_state != ReconnectState.PromptReconnect) return;
        s_retryCount = 0;
        StartReconnectAttempt();
        Plugin.Log.LogInfo($"Reconnect: user initiated reconnect to '{s_cachedRoomName}'");
    }

    public static void OnUserCancel()
    {
        Plugin.Log.LogInfo("Reconnect: user cancelled");
        s_state = ReconnectState.Idle;
        s_statusMessage = "";
        ClearCache();
    }

    public static void OnUserRetry()
    {
        if (s_state != ReconnectState.Failed) return;
        s_retryCount = 0;
        StartReconnectAttempt();
        Plugin.Log.LogInfo("Reconnect: user retrying");
    }

    private static void StartReconnectAttempt()
    {
        s_retryCount++;
        s_timeout = TimeoutSeconds;
        var maxRetries = ReconnectConfig.MaxRetries.Value;

        if (s_isCrashRecovery)
        {
            // After crash, wait for game's normal Photon connection, then rejoin
            s_state = ReconnectState.WaitingForMaster;
            s_statusMessage = $"Connecting to server... (attempt {s_retryCount}/{maxRetries})";
        }
        else if (s_retryCount == 1)
        {
            // First attempt: try ReconnectAndRejoin (single-step, fastest if
            // Photon still has cached session data)
            s_state = ReconnectState.Reconnecting;
            s_pendingAction = ReconnectAction.ReconnectAndRejoin;
            s_statusMessage = $"Reconnecting... (attempt {s_retryCount}/{maxRetries})";
        }
        else
        {
            // Fallback: game likely cleared Photon session (disconnect handler).
            // Try Reconnect() to re-establish connection, then ReJoinRoom().
            s_state = ReconnectState.WaitingForMaster;
            s_pendingAction = ReconnectAction.Reconnect;
            s_statusMessage = $"Reconnecting... (attempt {s_retryCount}/{maxRetries})";
        }
    }

    private static void TransitionToSuccess()
    {
        s_state = ReconnectState.Success;
        s_successTimer = SuccessDisplaySeconds;
        s_statusMessage = "Reconnected!";
        s_retryCount = 0;
        s_isCrashRecovery = false;
        Plugin.Log.LogInfo("Reconnect: successfully reconnected!");
    }

    private static void TransitionToWaitingRetry()
    {
        if (s_retryCount >= ReconnectConfig.MaxRetries.Value)
        {
            s_state = ReconnectState.Failed;
            s_statusMessage = "Reconnection failed.";
            Plugin.Log.LogWarning("Reconnect: all retries exhausted");
        }
        else
        {
            s_state = ReconnectState.WaitingRetry;
            s_retryTimer = ReconnectConfig.RetryDelaySeconds.Value;
        }
    }

    // --- Disk cache ---

    private static void SaveCache()
    {
        if (string.IsNullOrEmpty(s_cachedRoomName)) return;
        try
        {
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            File.WriteAllText(CacheFilePath, $"{s_cachedRoomName}|{timestamp}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Reconnect: cache save failed: {ex.Message}");
        }
    }

    private static void LoadCrashRecoveryCache()
    {
        try
        {
            if (!File.Exists(CacheFilePath)) return;

            var content = File.ReadAllText(CacheFilePath).Trim();
            var parts = content.Split('|');
            if (parts.Length != 2) { ClearCache(); return; }

            if (!long.TryParse(parts[1], out var timestamp)) { ClearCache(); return; }

            var age = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - timestamp;
            var maxAge = (ReconnectConfig.PlayerTtlMs.Value +
                          ReconnectConfig.EmptyRoomTtlMs.Value) / 1000;

            if (age > maxAge)
            {
                Plugin.Log.LogInfo($"Reconnect: cache expired ({age}s > {maxAge}s)");
                ClearCache();
                return;
            }

            s_cachedRoomName = parts[0];
            s_isCrashRecovery = true;
            s_state = ReconnectState.PromptReconnect;
            s_statusMessage = $"Previous session found. Reconnect to '{parts[0]}'?";
            Plugin.Log.LogInfo(
                $"Reconnect: crash recovery cache for '{parts[0]}' ({age}s old)");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Reconnect: cache load failed: {ex.Message}");
            ClearCache();
        }
    }

    public static void ClearCache()
    {
        try
        {
            if (File.Exists(CacheFilePath))
                File.Delete(CacheFilePath);
        }
        catch { /* ignore */ }
    }
}
