using System;
using Jotunn.Managers;
using UnityEngine;

namespace ValheimDeathrun.Camera
{
    /// <summary>
    /// Multiplayer-safe 2.5s client-side cinematic Killcam for ValheimDeathrun.
    /// NEVER mutates <c>UnityEngine.Time.timeScale</c>; achieves slow-motion feel strictly
    /// via eased FOV zoom (65° -&gt; 42°), dolly zoom (8m -&gt; 4.2m), damped 0.22x orbit pan,
    /// subtle vignette weight, and a zero-ZDO <c>sfx_gui_button</c> sting.
    /// </summary>
    public static class DeathrunKillcamController
    {
        public const float DefaultDurationSec = 2.5f;
        public const float SkipUnlockSec = 0.6f;
        public const float StartDistanceMeters = 8.0f;
        public const float EndDistanceMeters = 4.2f;
        public const float StartFovDeg = 65.0f;
        public const float EndFovDeg = 42.0f;
        public const float OrbitDampingFactor = 0.22f;

        private const float BaseOrbitDegPerSec = 48.0f;
        private const float KillcamPitchDeg = 22.0f;
        private const float StingPitch = 0.72f;
        private const float StingLifetimeSec = 2.0f;

        private static Vector3 _focusPos;
        private static float _durationSec = DefaultDurationSec;
        private static float _elapsedSec;
        private static float _orbitYaw;
        private static float _savedOriginalFov = StartFovDeg;
        private static bool _hasSavedOriginalFov;
        private static GameObject _inactiveHolder;

        public static bool IsKillcamActive { get; private set; }

        public static string ActiveCauseBanner { get; private set; } = string.Empty;

        public static string ActiveKillerBanner { get; private set; } = string.Empty;

        public static float RemainingSec { get; private set; }

        public static float VignetteAlpha { get; private set; }

        public static void StartKillcam(
            Vector3 focusPos,
            string killerLabel,
            string causeLabel,
            bool isTrap,
            float durationSec = 2.5f)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            float safeDuration = durationSec > 0.75f ? durationSec : DefaultDurationSec;

            if (!IsKillcamActive)
            {
                SnapshotOriginalFov();
            }

            _focusPos = focusPos;
            _durationSec = safeDuration;
            _elapsedSec = 0f;
            RemainingSec = safeDuration;
            VignetteAlpha = 0.14f;

            string cleanCause = string.IsNullOrWhiteSpace(causeLabel)
                ? (isTrap ? "Loki Trap" : "Elimination")
                : causeLabel.Trim();
            string cleanKiller = string.IsNullOrWhiteSpace(killerLabel)
                ? (isTrap ? "Loki" : "Rival")
                : killerLabel.Trim();

            ActiveCauseBanner = isTrap
                ? $"OBLITERATED BY: {cleanCause}"
                : $"ELIMINATED BY: {cleanCause}";
            ActiveKillerBanner = isTrap
                ? $"Pulled by {cleanKiller}"
                : cleanKiller;

            if (GameCamera.instance != null)
            {
                Vector3 toFocus = _focusPos - GameCamera.instance.transform.position;
                toFocus.y = 0f;
                _orbitYaw = toFocus.sqrMagnitude > 0.01f
                    ? Quaternion.LookRotation(toFocus.normalized, Vector3.up).eulerAngles.y
                    : GameCamera.instance.transform.eulerAngles.y;
            }
            else
            {
                _orbitYaw = 0f;
            }

            IsKillcamActive = true;
            PlayKillcamSting(focusPos);
        }

        public static void ApplyCameraFrame(GameCamera cam, float dt)
        {
            if (GUIManager.IsHeadless() || !IsKillcamActive)
            {
                return;
            }

            float safeDt = dt > 0f ? dt : Time.unscaledDeltaTime;
            if (safeDt <= 0f)
            {
                safeDt = 0.016f;
            }

            _elapsedSec += safeDt;
            RemainingSec = Mathf.Max(0f, _durationSec - _elapsedSec);

            bool skipped = _elapsedSec >= SkipUnlockSec &&
                           !IsTextInputActive() &&
                           Input.GetKeyDown(KeyCode.Space);

            if (skipped || _elapsedSec >= _durationSec)
            {
                Vector3 handoffPos = _focusPos + Vector3.up * 6f;
                RestoreOriginalFov(cam);
                ClearState();
                DeathrunSpectatorCameraPatches.EnterSpectator(handoffPos);
                return;
            }

            float t = Mathf.Clamp01(_elapsedSec / _durationSec);
            // Smooth cubic ease-out for cinematic slow-mo dolly & FOV tighten
            float inv = 1f - t;
            float eased = 1f - (inv * inv * inv);

            float distance = Mathf.Lerp(StartDistanceMeters, EndDistanceMeters, eased);
            float fov = Mathf.Lerp(StartFovDeg, EndFovDeg, eased);
            _orbitYaw = Mathf.Repeat(_orbitYaw + (BaseOrbitDegPerSec * OrbitDampingFactor * safeDt), 360f);
            VignetteAlpha = Mathf.Lerp(0.12f, 0.36f, Mathf.Sin(t * Mathf.PI));

            Vector3 lookTarget = _focusPos + new Vector3(0f, 1.0f, 0f);
            Quaternion orbitRot = Quaternion.Euler(KillcamPitchDeg, _orbitYaw, 0f);
            Vector3 desiredCamPos = DeathrunSpectatorCameraPatches.ClampToSector(
                lookTarget - (orbitRot * Vector3.forward) * distance);

            if (cam != null)
            {
                Vector3 lookDir = lookTarget - desiredCamPos;
                cam.transform.position = desiredCamPos;
                cam.transform.rotation = lookDir.sqrMagnitude > 0.0001f
                    ? Quaternion.LookRotation(lookDir.normalized, Vector3.up)
                    : orbitRot;

                if (cam.m_camera != null)
                {
                    cam.m_camera.fieldOfView = fov;
                }

                cam.UpdateListner();
            }

            ZNet.instance?.SetReferencePosition(lookTarget);
        }

        public static void CancelKillcam()
        {
            if (!GUIManager.IsHeadless() && (IsKillcamActive || _hasSavedOriginalFov))
            {
                RestoreOriginalFov(GameCamera.instance);
            }

            ClearState();
        }

        private static void ClearState()
        {
            IsKillcamActive = false;
            ActiveCauseBanner = string.Empty;
            ActiveKillerBanner = string.Empty;
            RemainingSec = 0f;
            VignetteAlpha = 0f;
            _elapsedSec = 0f;
            _hasSavedOriginalFov = false;
        }

        private static void SnapshotOriginalFov()
        {
            GameCamera cam = GameCamera.instance;
            if (cam != null && cam.m_camera != null && cam.m_camera.fieldOfView > 10f)
            {
                _savedOriginalFov = cam.m_camera.fieldOfView;
            }
            else
            {
                _savedOriginalFov = StartFovDeg;
            }

            _hasSavedOriginalFov = true;
        }

        private static void RestoreOriginalFov(GameCamera cam)
        {
            if (!_hasSavedOriginalFov)
            {
                return;
            }

            GameCamera targetCam = cam != null ? cam : GameCamera.instance;
            if (targetCam != null && targetCam.m_camera != null)
            {
                targetCam.m_camera.fieldOfView = _savedOriginalFov;
            }

            _hasSavedOriginalFov = false;
        }

        private static bool IsTextInputActive()
        {
            if (global::Console.IsVisible() || TextInput.IsVisible())
            {
                return true;
            }

            if (Chat.instance != null && Chat.instance.HasFocus())
            {
                return true;
            }

            return false;
        }

        private static void PlayKillcamSting(Vector3 pos)
        {
            if (GUIManager.IsHeadless() || ZNetScene.instance == null)
            {
                return;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab("sfx_gui_button");
            if (prefab == null)
            {
                return;
            }

            EnsureInactiveHolder();

            GameObject clone = null;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity, _inactiveHolder.transform);
            }
            finally
            {
                ZNetView.m_forceDisableInit = false;
            }

            if (clone == null)
            {
                return;
            }

            StripNetworkAndPhysicsComponents(clone);

            AudioSource[] sources = clone.GetComponentsInChildren<AudioSource>(true);
            for (int i = 0; i < sources.Length; i++)
            {
                if (sources[i] != null)
                {
                    sources[i].spatialBlend = 0f;
                    sources[i].pitch = StingPitch;
                }
            }

            clone.transform.SetParent(null, true);
            clone.SetActive(true);
            UnityEngine.Object.Destroy(clone, StingLifetimeSec);
        }

        private static void EnsureInactiveHolder()
        {
            if (_inactiveHolder != null)
            {
                if (_inactiveHolder.activeSelf)
                {
                    _inactiveHolder.SetActive(false);
                }

                return;
            }

            _inactiveHolder = new GameObject("ValheimDeathrun_KillcamStaging");
            _inactiveHolder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(_inactiveHolder);
        }

        private static void StripNetworkAndPhysicsComponents(GameObject root)
        {
            StripComponents<ZNetView>(root);
            StripComponents<ZSyncTransform>(root);
            StripComponents<Rigidbody>(root);
            StripComponents<Collider>(root);
            StripComponents<Piece>(root);
            StripComponents<WearNTear>(root);
        }

        private static void StripComponents<T>(GameObject root) where T : Component
        {
            T[] found = root.GetComponentsInChildren<T>(true);
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(found[i]);
                }
            }
        }
    }
}
