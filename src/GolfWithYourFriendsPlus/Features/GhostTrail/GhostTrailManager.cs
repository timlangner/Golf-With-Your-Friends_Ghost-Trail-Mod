using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace GolfWithYourFriendsPlus.Features.GhostTrail;

public static class GhostTrailManager
{
    private const float SampleInterval = 0.02f; // 50Hz — every other physics frame at 100Hz
    private const int MaxPositions = 2000;

    private static readonly Dictionary<IntPtr, BallTrailState> _states = new();

    private class BallTrailState
    {
        public readonly List<Vector3> CurrentPositions = new();
        public Vector3[] LastShotPositions;
        public Vector3 LastRecordedPosition;
        public float SampleTimer;
        public TrailLine Trail;
    }

    public static void RegisterBall(IntPtr ballPtr)
    {
        // If state already exists for this pointer (same ball re-found after
        // transition), keep the existing state including the visible trail.
        if (_states.ContainsKey(ballPtr))
            return;

        _states[ballPtr] = new BallTrailState();
        Plugin.Log.LogInfo("GhostTrailManager: registered ball");
    }

    public static void UnregisterBall(IntPtr ballPtr)
    {
        if (_states.TryGetValue(ballPtr, out var state))
        {
            state.Trail?.Destroy();
            _states.Remove(ballPtr);
        }
    }

    public static void RecordPosition(IntPtr ballPtr, Vector3 position, float deltaTime)
    {
        if (!_states.TryGetValue(ballPtr, out var state))
            return;

        // Reject invalid positions
        if (float.IsNaN(position.x) || float.IsNaN(position.y) || float.IsNaN(position.z))
            return;
        if (float.IsInfinity(position.x) || float.IsInfinity(position.y) || float.IsInfinity(position.z))
            return;

        state.SampleTimer += deltaTime;
        if (state.SampleTimer < SampleInterval)
            return;

        state.SampleTimer = 0f;

        // Skip if ball barely moved
        if (Vector3.Distance(state.LastRecordedPosition, position) < 0.01f)
            return;

        // Hard cap to prevent unbounded growth
        if (state.CurrentPositions.Count >= MaxPositions)
            return;

        state.LastRecordedPosition = position;
        state.CurrentPositions.Add(position);
    }

    public static void OnReset(IntPtr ballPtr)
    {
        if (!_states.TryGetValue(ballPtr, out var state))
            return;

        if (state.CurrentPositions.Count > 1)
        {
            state.LastShotPositions = state.CurrentPositions.ToArray();
            Plugin.Log.LogInfo($"GhostTrailManager: saved {state.LastShotPositions.Length} positions, showing trail");
            ShowTrail(state);
        }

        state.CurrentPositions.Clear();
        state.SampleTimer = 0f;
    }

    public static void OnNewShot(IntPtr ballPtr)
    {
        if (!_states.TryGetValue(ballPtr, out var state))
            return;

        state.Trail?.Hide();
        state.CurrentPositions.Clear();
        state.SampleTimer = 0f;
    }

    public static void Cleanup()
    {
        foreach (var state in _states.Values)
            state.Trail?.Destroy();

        _states.Clear();
    }

    private static void ShowTrail(BallTrailState state)
    {
        var positions = state.LastShotPositions;
        if (positions == null || positions.Length < 2)
            return;

        try
        {
            state.Trail ??= new TrailLine();
            state.Trail.Show(positions);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"GhostTrailManager: failed to show trail: {ex.Message}");
        }
    }

    private class TrailLine
    {
        private GameObject _go;
        private LineRenderer _lr;

        /// <summary>
        /// Creates or recreates the trail objects if they were destroyed
        /// (e.g. by a scene transition despite DontDestroyOnLoad).
        /// </summary>
        private void EnsureCreated()
        {
            // Check if our objects were destroyed by something external.
            // Use managed Pointer check to avoid IL2CPP operator== crash.
            bool goAlive = !ReferenceEquals(_go, null) && _go.Pointer != IntPtr.Zero;
            bool lrAlive = !ReferenceEquals(_lr, null) && _lr.Pointer != IntPtr.Zero;

            if (goAlive && lrAlive)
                return;

            // Recreate from scratch
            _go = new GameObject("GhostTrailLine");
            _go.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(_go);

            _lr = _go.AddComponent<LineRenderer>();
            _lr.useWorldSpace = true;

            var shader = Shader.Find("Sprites/Default");
            if (shader != null)
                _lr.material = new Material(shader);

            _lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _lr.receiveShadows = false;

            _go.SetActive(false);
        }

        public void Show(Vector3[] positions)
        {
            EnsureCreated();

            var color = GhostTrailConfig.GetTrailColor();
            var width = GhostTrailConfig.TrailWidth.Value;

            _lr.startColor = color;
            _lr.endColor = color;
            _lr.startWidth = width;
            _lr.endWidth = width;
            _lr.positionCount = positions.Length;

            var il2cppPositions = new Il2CppStructArray<Vector3>(positions.Length);
            for (int i = 0; i < positions.Length; i++)
                il2cppPositions[i] = positions[i];

            _lr.SetPositions(il2cppPositions);
            _go.SetActive(true);
        }

        public void Hide()
        {
            if (!ReferenceEquals(_go, null) && _go.Pointer != IntPtr.Zero)
                _go.SetActive(false);
        }

        public void Destroy()
        {
            if (!ReferenceEquals(_go, null) && _go.Pointer != IntPtr.Zero)
                UnityEngine.Object.Destroy(_go);
            _go = null;
            _lr = null;
        }
    }
}
