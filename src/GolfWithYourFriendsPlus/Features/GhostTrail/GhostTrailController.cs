using System;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace GolfWithYourFriendsPlus.Features.GhostTrail;

public class GhostTrailController : MonoBehaviour
{
    private const float ResetDistanceThreshold = 3f;
    private const float BallSearchInterval = 1f;

    // Static managed references — safe for C# static fields (not IL2CPP instance fields).
    // BallMovement reference uses Unity's operator== to detect destroyed objects.
    private static BallMovement s_ball;
    private static Vector3 s_lastPosition;
    private static bool s_trailVisible;
    private static int s_lastHitCount;
    private static bool s_initialized;
    private static float s_searchCooldown;
    private static bool s_suppressNextJump;

    static GhostTrailController()
    {
        ClassInjector.RegisterTypeInIl2Cpp<GhostTrailController>();
    }

    public GhostTrailController(IntPtr ptr) : base(ptr) { }

    private void Update()
    {
        if (!GhostTrailConfig.Enabled.Value)
            return;

        // Ball destroyed or not yet found — search for it
        // Unity's operator== returns true for "== null" on destroyed objects
        if (!s_initialized || s_ball == null)
        {
            if (s_initialized)
                ResetState(); // was initialized but ball got destroyed

            s_searchCooldown -= Time.deltaTime;
            if (s_searchCooldown > 0f)
                return;

            s_searchCooldown = BallSearchInterval;
            TryFindBall();
            return;
        }

        try
        {
            var player = s_ball.Player;
            if (player == null) return;

            int hitCount = player.HitCounter;

            // Hole transition: hit counter drops
            if (hitCount < s_lastHitCount)
            {
                GhostTrailManager.OnNewShot(s_ball.Pointer);
                s_trailVisible = false;
                s_suppressNextJump = true;
                s_lastHitCount = hitCount;
                return;
            }

            // New shot: hit counter increased
            if (hitCount > s_lastHitCount)
            {
                GhostTrailManager.OnNewShot(s_ball.Pointer);
                s_trailVisible = false;
                s_suppressNextJump = true;
            }

            s_lastHitCount = hitCount;

            // Position sampling + reset detection (done in Update for safety)
            var currentPos = s_ball.transform.position;

            if (s_lastPosition != Vector3.zero && !s_suppressNextJump)
            {
                float distance = Vector3.Distance(s_lastPosition, currentPos);
                if (distance > ResetDistanceThreshold)
                {
                    if (s_trailVisible)
                        GhostTrailManager.OnNewShot(s_ball.Pointer);

                    GhostTrailManager.OnReset(s_ball.Pointer);
                    s_trailVisible = true;
                    s_suppressNextJump = true;
                }
            }
            else
            {
                s_suppressNextJump = false;
            }

            s_lastPosition = currentPos;
            GhostTrailManager.RecordPosition(s_ball.Pointer, currentPos, Time.deltaTime);
        }
        catch
        {
            ResetState();
        }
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
                    s_lastPosition = ball.transform.position;
                    s_trailVisible = false;
                    s_initialized = true;
                    s_suppressNextJump = true;

                    var player = ball.Player;
                    s_lastHitCount = player != null ? player.HitCounter : 0;

                    GhostTrailManager.RegisterBall(ball.Pointer);
                    Plugin.Log.LogInfo("Ghost trail: locked onto local player's ball!");
                    return;
                }
            }
            catch
            {
                continue;
            }
        }
    }

    private static void ResetState()
    {
        if (s_ball != null)
        {
            try
            {
                GhostTrailManager.OnNewShot(s_ball.Pointer);
                GhostTrailManager.UnregisterBall(s_ball.Pointer);
            }
            catch { }
        }

        s_ball = null;
        s_initialized = false;
        s_lastPosition = Vector3.zero;
        s_searchCooldown = 0f;
        s_trailVisible = false;
        s_suppressNextJump = false;
    }
}
