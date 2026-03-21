using System;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace GolfWithYourFriendsPlus.Features.GhostTrail;

public class GhostTrailController : MonoBehaviour
{
    private const float ResetDistanceThreshold = 3f;
    private const float BallSearchInterval = 1f;
    private const float InitialSearchDelay = 10f;
    private const float TransitionCooldownDuration = 0.5f;

    private static BallMovement s_ball;
    private static IntPtr s_ballPtr;
    private static Vector3 s_lastPosition;
    private static bool s_trailVisible;
    private static int s_lastHitCount;
    private static bool s_initialized;
    private static float s_searchCooldown = InitialSearchDelay;
    private static bool s_suppressNextJump;
    private static bool s_faulted;
    private static float s_transitionCooldown;

    static GhostTrailController()
    {
        ClassInjector.RegisterTypeInIl2Cpp<GhostTrailController>();
    }

    public GhostTrailController(IntPtr ptr) : base(ptr) { }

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
            Plugin.Log.LogError($"GhostTrailController crashed and has been disabled: {ex}");
        }
    }

    private static void UpdateInternal()
    {
        if (!GhostTrailConfig.Enabled.Value)
            return;

        // During cooldown after a transition, the ball reference has already been
        // dropped. Don't do anything — just wait for the game to stabilize.
        if (s_transitionCooldown > 0f)
        {
            s_transitionCooldown -= Time.deltaTime;
            return;
        }

        // Ball not found — search for it.
        // Only managed-side checks here: ReferenceEquals + Pointer field read.
        // NO Unity operator== (it goes through IL2CPP and can native-crash on
        // a destroyed object whose memory was reused).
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
        // Access transform FIRST — it's a Unity built-in method with a proper
        // destroyed-object check that returns null instead of crashing.
        // Custom properties like .Player have NO alive check in IL2CPP and will
        // access freed native memory on a destroyed object → native crash.
        int hitCount;
        Vector3 currentPos;
        try
        {
            var transform = s_ball.transform;
            if (ReferenceEquals(transform, null) || transform.Pointer == IntPtr.Zero)
            {
                DropBallReference();
                return;
            }

            currentPos = transform.position;

            var player = s_ball.Player;
            if (ReferenceEquals(player, null) || player.Pointer == IntPtr.Zero)
            {
                DropBallReference();
                return;
            }

            hitCount = player.HitCounter;
        }
        catch
        {
            DropBallReference();
            return;
        }

        // --- From here on, use ONLY cached values. No more IL2CPP access. ---

        // Hole transition: hit counter drops — ball is being teleported to next hole.
        if (hitCount < s_lastHitCount)
        {
            GhostTrailManager.OnNewShot(s_ballPtr);
            s_trailVisible = false;
            s_lastHitCount = hitCount;
            EnterTransitionCooldown();
            return;
        }

        // New shot: hit counter increased
        if (hitCount > s_lastHitCount)
        {
            GhostTrailManager.OnNewShot(s_ballPtr);
            s_trailVisible = false;
            s_suppressNextJump = true;
        }

        s_lastHitCount = hitCount;

        // Position sampling + reset detection
        if (s_lastPosition != Vector3.zero && !s_suppressNextJump)
        {
            float distance = Vector3.Distance(s_lastPosition, currentPos);
            if (distance > ResetDistanceThreshold)
            {
                if (s_trailVisible)
                    GhostTrailManager.OnNewShot(s_ballPtr);

                GhostTrailManager.OnReset(s_ballPtr);
                s_trailVisible = true;
                s_lastPosition = currentPos;
                EnterTransitionCooldown();
                return;
            }
        }
        else
        {
            s_suppressNextJump = false;
        }

        s_lastPosition = currentPos;
        GhostTrailManager.RecordPosition(s_ballPtr, currentPos, Time.deltaTime);
    }

    /// <summary>
    /// Drop the ball reference and enter cooldown. The ball reference is set to
    /// null so we NEVER access a potentially destroyed IL2CPP object after a
    /// transition. The trail stays visible in the manager — it's not unregistered.
    /// After the cooldown, FindObjectsOfType will re-find the ball fresh.
    /// </summary>
    private static void EnterTransitionCooldown()
    {
        s_ball = null;
        s_initialized = false;
        s_suppressNextJump = false;
        s_transitionCooldown = TransitionCooldownDuration;
        // Keep s_ballPtr, s_lastHitCount, s_lastPosition, s_trailVisible —
        // needed when re-finding the ball to resume tracking correctly.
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
                    var newPtr = ball.Pointer;

                    // If we had a previous ball with a DIFFERENT pointer, the old
                    // ball was destroyed and a new one created. Clean up old state.
                    if (s_ballPtr != IntPtr.Zero && s_ballPtr != newPtr)
                    {
                        GhostTrailManager.UnregisterBall(s_ballPtr);
                    }

                    s_ball = ball;
                    s_ballPtr = newPtr;
                    s_lastPosition = ball.transform.position;
                    s_initialized = true;
                    s_suppressNextJump = true;

                    var player = ball.Player;
                    s_lastHitCount = player != null ? player.HitCounter : 0;

                    GhostTrailManager.RegisterBall(s_ballPtr);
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

    /// <summary>
    /// Drop ball reference without touching the manager. Trail stays visible.
    /// Used when ball may be in an invalid state and we can't safely call
    /// any IL2CPP methods on it.
    /// </summary>
    private static void DropBallReference()
    {
        s_ball = null;
        s_initialized = false;
        s_lastPosition = Vector3.zero;
        s_searchCooldown = BallSearchInterval;
        s_suppressNextJump = false;
        s_transitionCooldown = 0f;
        // Keep s_ballPtr and s_trailVisible — manager state is preserved.
    }
}
