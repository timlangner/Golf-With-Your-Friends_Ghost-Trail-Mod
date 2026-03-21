using System;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace GolfWithYourFriendsPlus.Features.Reconnect;

public class ReconnectController : MonoBehaviour
{
    private static bool s_faulted;

    static ReconnectController()
    {
        ClassInjector.RegisterTypeInIl2Cpp<ReconnectController>();
    }

    public ReconnectController(IntPtr ptr) : base(ptr) { }

    private void Update()
    {
        if (s_faulted || !ReconnectConfig.Enabled.Value)
            return;

        try
        {
            UpdateInternal();
        }
        catch (Exception ex)
        {
            s_faulted = true;
            Plugin.Log.LogError($"ReconnectController crashed and has been disabled: {ex}");
        }
    }

    private static void UpdateInternal()
    {
        // Read ALL IL2CPP properties in one try-catch block
        bool connected;
        bool inRoom;
        string roomName;
        try
        {
            connected = PhotonNetwork.connected;
            inRoom = PhotonNetwork.inRoom;
            roomName = inRoom ? PhotonNetwork.room?.Name : null;
        }
        catch
        {
            // Photon not initialized yet
            return;
        }

        ReconnectManager.Update(Time.deltaTime, connected, inRoom, roomName);

        // Execute any pending Photon API actions
        var action = ReconnectManager.ConsumePendingAction();
        if (action == ReconnectManager.ReconnectAction.None)
            return;

        try
        {
            bool result;
            switch (action)
            {
                case ReconnectManager.ReconnectAction.ReconnectAndRejoin:
                    if (connected)
                    {
                        // Already connected (game reconnected on its own) —
                        // skip reconnect, go straight to rejoin
                        result = PhotonNetwork.ReJoinRoom(ReconnectManager.CachedRoomName);
                        Plugin.Log.LogInfo(
                            $"Reconnect: already connected, ReJoinRoom('{ReconnectManager.CachedRoomName}') = {result}");
                    }
                    else
                    {
                        result = PhotonNetwork.ReconnectAndRejoin();
                        Plugin.Log.LogInfo($"Reconnect: ReconnectAndRejoin() = {result}");
                    }
                    ReconnectManager.OnActionResult(result);
                    break;

                case ReconnectManager.ReconnectAction.Reconnect:
                    if (connected)
                    {
                        Plugin.Log.LogInfo("Reconnect: already connected, skipping Reconnect()");
                    }
                    else
                    {
                        result = PhotonNetwork.Reconnect();
                        Plugin.Log.LogInfo($"Reconnect: Reconnect() = {result}");
                        // Don't call OnActionResult — WaitingForMaster monitors
                        // connection state and will proceed when connected
                    }
                    break;

                case ReconnectManager.ReconnectAction.ReJoinRoom:
                    result = PhotonNetwork.ReJoinRoom(ReconnectManager.CachedRoomName);
                    Plugin.Log.LogInfo(
                        $"Reconnect: ReJoinRoom('{ReconnectManager.CachedRoomName}') = {result}");
                    ReconnectManager.OnActionResult(result);
                    break;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Reconnect: Photon API call threw: {ex.Message}");
            if (action != ReconnectManager.ReconnectAction.Reconnect)
                ReconnectManager.OnActionResult(false);
        }
    }

    private void OnGUI()
    {
        if (s_faulted)
            return;

        try
        {
            OnGUIInternal();
        }
        catch (Exception ex)
        {
            s_faulted = true;
            Plugin.Log.LogError($"ReconnectController.OnGUI crashed: {ex}");
        }
    }

    private static void OnGUIInternal()
    {
        var state = ReconnectManager.CurrentState;
        if (state == ReconnectManager.ReconnectState.Idle ||
            state == ReconnectManager.ReconnectState.Monitoring)
            return;

        // Panel dimensions
        float pw = 360f, ph = 100f;
        float px = (Screen.width - pw) / 2f;
        float py = 40f;

        GUI.Box(new Rect(px, py, pw, ph), "Golf With Your Friends+");

        // Status message
        GUI.Label(new Rect(px + 15f, py + 25f, pw - 30f, 30f),
            ReconnectManager.StatusMessage);

        // Button layout
        float bw = 130f, bh = 28f;
        float by = py + ph - bh - 10f;
        float gap = 20f;
        float bx = px + (pw - bw * 2 - gap) / 2f;

        switch (state)
        {
            case ReconnectManager.ReconnectState.PromptReconnect:
                if (GUI.Button(new Rect(bx, by, bw, bh), "Reconnect"))
                    ReconnectManager.OnUserReconnect();
                if (GUI.Button(new Rect(bx + bw + gap, by, bw, bh), "Cancel"))
                    ReconnectManager.OnUserCancel();
                break;

            case ReconnectManager.ReconnectState.Failed:
                if (GUI.Button(new Rect(bx, by, bw, bh), "Retry"))
                    ReconnectManager.OnUserRetry();
                if (GUI.Button(new Rect(bx + bw + gap, by, bw, bh), "Cancel"))
                    ReconnectManager.OnUserCancel();
                break;

            // Reconnecting, WaitingRetry, WaitingForMaster, Rejoining, Success
            // — just show status message, no buttons
        }
    }
}
