using System;
using System.Collections.Generic;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using ValheimDeathrun.Core;
using ValheimDeathrun.UI;

namespace ValheimDeathrun.Camera
{
    /// <summary>
    /// Dual-mode spectator camera for ValheimDeathrun (Target Orbit + 6-DOF Freecam)
    /// and Harmony host for <see cref="DeathrunKillcamController"/>.
    /// Strictly client-side (gated with <see cref="GUIManager.IsHeadless"/>) and uses
    /// parameterless Valheim 1.0 <see cref="ZInput.GetJoyRightStickX"/> / <see cref="ZInput.GetJoyRightStickY"/>.
    /// </summary>
    public static class DeathrunSpectatorCameraPatches
    {
        public const float SectorClampHalfSpanXZ = 95f;
        public const float SectorClampMinDeltaY = -35f;
        public const float SectorClampMaxDeltaY = 65f;
        public const float BaseFreecamSpeed = 14f;
        public const float BoostMultiplier = 2.2f;
        public const float BoostFreecamSpeed = 31f;
        public const float MinOrbitDistance = 2.5f;
        public const float MaxOrbitDistance = 14.0f;

        private const float DefaultOrbitDistance = 6.0f;
        private const float OrbitSmoothTime = 0.10f;
        private const float MouseSensitivity = 2.5f;
        private const float StickYawSpeed = 145f;
        private const float StickPitchSpeed = 115f;
        private const float StickDeadzone = 0.10f;
        private const float MinPitchDeg = -85f;
        private const float MaxPitchDeg = 85f;

        private static readonly List<(Vector3 Pos, string Label)> Targets = new List<(Vector3 Pos, string Label)>(16);

        private static Vector3 _dronePos;
        private static float _yaw;
        private static float _pitch = 18f;
        private static float _orbitDistance = DefaultOrbitDistance;
        private static int _targetIndex;
        private static Vector3 _smoothedFocus;
        private static Vector3 _focusVelocity;
        private static bool _focusInitialized;

        public static bool IsSpectatorCamActive { get; private set; }

        public static bool IsFreecamMode { get; private set; }

        public static string CurrentTargetLabel { get; private set; } = string.Empty;

        public static void EnterSpectator(Vector3 startPos)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            IsSpectatorCamActive = true;
            IsFreecamMode = Targets.Count == 0;
            _targetIndex = 0;
            _focusInitialized = false;
            _focusVelocity = Vector3.zero;
            _orbitDistance = Mathf.Clamp(_orbitDistance, MinOrbitDistance, MaxOrbitDistance);
            _dronePos = ClampToSector(startPos);

            if (GameCamera.instance != null)
            {
                Vector3 euler = GameCamera.instance.transform.eulerAngles;
                _yaw = euler.y;
                _pitch = NormalizePitch(euler.x);
            }
            else if (Player.m_localPlayer != null)
            {
                _yaw = Player.m_localPlayer.transform.eulerAngles.y;
                _pitch = 18f;
            }
            else
            {
                _yaw = 0f;
                _pitch = 18f;
            }

            RefreshTargetLabel();

            if (!IsUiBlockingCameraInput())
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        public static void ExitSpectator()
        {
            bool wasActive = IsSpectatorCamActive;
            IsSpectatorCamActive = false;
            IsFreecamMode = false;
            CurrentTargetLabel = string.Empty;
            _targetIndex = 0;
            _focusInitialized = false;
            _focusVelocity = Vector3.zero;
            Targets.Clear();

            if (wasActive && !GUIManager.IsHeadless())
            {
                Player local = Player.m_localPlayer;
                if (local != null && ZNet.instance != null)
                {
                    ZNet.instance.SetReferencePosition(local.transform.position);
                }
            }
        }

        public static void UpdateTargets(IReadOnlyList<(Vector3 Pos, string Label)> targets)
        {
            string previousLabel = string.Empty;
            if (!IsFreecamMode && _targetIndex >= 0 && _targetIndex < Targets.Count)
            {
                previousLabel = Targets[_targetIndex].Label ?? string.Empty;
            }

            Targets.Clear();
            if (targets != null)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    (Vector3 Pos, string Label) entry = targets[i];
                    if (IsFiniteVector(entry.Pos))
                    {
                        Targets.Add((entry.Pos, entry.Label ?? string.Empty));
                    }
                }
            }

            if (Targets.Count == 0)
            {
                _targetIndex = 0;
                _focusInitialized = false;
                _focusVelocity = Vector3.zero;
                if (IsSpectatorCamActive)
                {
                    IsFreecamMode = true;
                }

                RefreshTargetLabel();
                return;
            }

            if (!string.IsNullOrEmpty(previousLabel))
            {
                for (int i = 0; i < Targets.Count; i++)
                {
                    if (string.Equals(Targets[i].Label, previousLabel, StringComparison.Ordinal))
                    {
                        _targetIndex = i;
                        RefreshTargetLabel();
                        return;
                    }
                }
            }

            if (_targetIndex >= Targets.Count)
            {
                _targetIndex = 0;
            }

            RefreshTargetLabel();
        }

        /// <summary>
        /// Pure clamping helper constraining spectator positions to the SE Deathrun sky sector.
        /// </summary>
        public static Vector3 ClampToSector(Vector3 pos)
        {
            float clampedX = Mathf.Clamp(
                pos.x,
                DeathrunConstants.CourseCenterX - SectorClampHalfSpanXZ,
                DeathrunConstants.CourseCenterX + SectorClampHalfSpanXZ);
            float clampedY = Mathf.Clamp(
                pos.y,
                DeathrunConstants.CourseAltitudeY + SectorClampMinDeltaY,
                DeathrunConstants.CourseAltitudeY + SectorClampMaxDeltaY);
            float clampedZ = Mathf.Clamp(
                pos.z,
                DeathrunConstants.CourseCenterZ - SectorClampHalfSpanXZ,
                DeathrunConstants.CourseCenterZ + SectorClampHalfSpanXZ);
            return new Vector3(clampedX, clampedY, clampedZ);
        }

        private static void StepSpectator(float dt)
        {
            float safeDt = dt > 0f ? dt : Time.unscaledDeltaTime;
            if (safeDt <= 0f)
            {
                safeDt = 0.016f;
            }

            if (!IsUiBlockingCameraInput())
            {
                // Mouse look + Valheim 1.0 parameterless right-stick orbit/look
                float mouseX = Input.GetAxis("Mouse X");
                float mouseY = Input.GetAxis("Mouse Y");
                _yaw += mouseX * MouseSensitivity;
                _pitch -= mouseY * MouseSensitivity;

                float stickX = ZInput.GetJoyRightStickX();
                float stickY = ZInput.GetJoyRightStickY();
                if (Mathf.Abs(stickX) > StickDeadzone)
                {
                    _yaw += stickX * StickYawSpeed * safeDt;
                }

                if (Mathf.Abs(stickY) > StickDeadzone)
                {
                    _pitch -= stickY * StickPitchSpeed * safeDt;
                }

                _yaw = Mathf.Repeat(_yaw, 360f);
                _pitch = Mathf.Clamp(_pitch, MinPitchDeg, MaxPitchDeg);

                // Toggle 6-DOF Freecam via RMB
                if (Input.GetMouseButtonDown(1))
                {
                    if (IsFreecamMode && Targets.Count > 0)
                    {
                        IsFreecamMode = false;
                        _focusInitialized = false;
                        _focusVelocity = Vector3.zero;
                    }
                    else
                    {
                        IsFreecamMode = true;
                        _focusInitialized = false;
                        _focusVelocity = Vector3.zero;
                    }

                    RefreshTargetLabel();
                }

                // Cycle living targets on [;] or LMB
                if (Input.GetKeyDown(KeyCode.Semicolon) || Input.GetMouseButtonDown(0))
                {
                    if (Targets.Count > 0)
                    {
                        if (IsFreecamMode)
                        {
                            IsFreecamMode = false;
                            _targetIndex = Mathf.Clamp(_targetIndex, 0, Targets.Count - 1);
                        }
                        else
                        {
                            _targetIndex = (_targetIndex + 1) % Targets.Count;
                        }

                        _focusInitialized = false;
                        _focusVelocity = Vector3.zero;
                        RefreshTargetLabel();
                    }
                }

                // Pressing WASD switches smoothly into 6-DOF Freecam
                bool pressedWasd =
                    Input.GetKey(KeyCode.W) ||
                    Input.GetKey(KeyCode.A) ||
                    Input.GetKey(KeyCode.S) ||
                    Input.GetKey(KeyCode.D);

                if (pressedWasd && !IsFreecamMode)
                {
                    IsFreecamMode = true;
                    _focusInitialized = false;
                    _focusVelocity = Vector3.zero;
                    RefreshTargetLabel();
                }

                // Scroll wheel zoom in Target Orbit mode [2.5m, 14m]
                float scroll = Input.GetAxis("Mouse ScrollWheel");
                if (!IsFreecamMode && Mathf.Abs(scroll) > 0.0001f)
                {
                    _orbitDistance = Mathf.Clamp(_orbitDistance - scroll * 5.0f, MinOrbitDistance, MaxOrbitDistance);
                }

                if (IsFreecamMode)
                {
                    Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
                    Vector3 move = Vector3.zero;
                    if (Input.GetKey(KeyCode.W)) move += rot * Vector3.forward;
                    if (Input.GetKey(KeyCode.S)) move -= rot * Vector3.forward;
                    if (Input.GetKey(KeyCode.D)) move += rot * Vector3.right;
                    if (Input.GetKey(KeyCode.A)) move -= rot * Vector3.right;
                    if (Input.GetKey(KeyCode.Space)) move += Vector3.up;
                    if (Input.GetKey(KeyCode.LeftControl)) move += Vector3.down;

                    if (move.sqrMagnitude > 1f)
                    {
                        move.Normalize();
                    }

                    float speed = Input.GetKey(KeyCode.LeftShift)
                        ? Mathf.Min(BoostFreecamSpeed, BaseFreecamSpeed * BoostMultiplier)
                        : BaseFreecamSpeed;

                    _dronePos = ClampToSector(_dronePos + move * (speed * safeDt));
                }
            }

            if (!IsFreecamMode)
            {
                if (Targets.Count == 0)
                {
                    IsFreecamMode = true;
                    _focusInitialized = false;
                    _focusVelocity = Vector3.zero;
                    RefreshTargetLabel();
                }
                else
                {
                    int idx = Mathf.Clamp(_targetIndex, 0, Targets.Count - 1);
                    Vector3 desiredFocus = Targets[idx].Pos + new Vector3(0f, 1.4f, 0f);

                    if (!_focusInitialized)
                    {
                        _smoothedFocus = desiredFocus;
                        _focusVelocity = Vector3.zero;
                        _focusInitialized = true;
                    }
                    else
                    {
                        _smoothedFocus = Vector3.SmoothDamp(
                            _smoothedFocus,
                            desiredFocus,
                            ref _focusVelocity,
                            OrbitSmoothTime,
                            Mathf.Infinity,
                            safeDt);
                    }

                    Quaternion orbitRot = Quaternion.Euler(_pitch, _yaw, 0f);
                    _dronePos = ClampToSector(_smoothedFocus - (orbitRot * Vector3.forward) * _orbitDistance);
                }
            }

            ZNet.instance?.SetReferencePosition(_dronePos);
        }

        private static void RefreshTargetLabel()
        {
            if (!IsSpectatorCamActive)
            {
                CurrentTargetLabel = string.Empty;
                return;
            }

            if (IsFreecamMode || Targets.Count == 0)
            {
                CurrentTargetLabel = "Freecam";
                return;
            }

            int idx = Mathf.Clamp(_targetIndex, 0, Targets.Count - 1);
            string label = Targets[idx].Label;
            CurrentTargetLabel = string.IsNullOrWhiteSpace(label) ? "Runner" : label;
        }

        private static bool IsUiBlockingCameraInput()
        {
            if (DeathrunHostMenuModal.IsOpen || DeathrunFinaleVoteModal.IsOpen)
            {
                return true;
            }

            if (Menu.IsVisible() ||
                global::Console.IsVisible() ||
                TextInput.IsVisible() ||
                (InventoryGui.instance != null && InventoryGui.IsVisible()))
            {
                return true;
            }

            if (Chat.instance != null && Chat.instance.HasFocus())
            {
                return true;
            }

            return false;
        }

        private static float NormalizePitch(float rawEulerX)
        {
            float p = rawEulerX;
            if (p > 180f)
            {
                p -= 360f;
            }

            return Mathf.Clamp(p, MinPitchDeg, MaxPitchDeg);
        }

        private static bool IsFiniteVector(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
                   !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
                   !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        [HarmonyPatch(typeof(GameCamera), nameof(GameCamera.UpdateCamera), new[] { typeof(float) })]
        [HarmonyPriority(Priority.High)]
        private static class GameCameraUpdateCameraPatch
        {
            private static bool Prefix(GameCamera __instance, float dt)
            {
                if (GUIManager.IsHeadless())
                {
                    return true;
                }

                if (DeathrunKillcamController.IsKillcamActive)
                {
                    DeathrunKillcamController.ApplyCameraFrame(__instance, dt);
                    return false;
                }

                if (!IsSpectatorCamActive)
                {
                    return true;
                }

                StepSpectator(dt);

                if (__instance != null)
                {
                    Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
                    __instance.transform.position = _dronePos;
                    __instance.transform.rotation = rot;
                    __instance.UpdateListner();
                }

                return false;
            }
        }
    }
}
