using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Arena
{
    /// <summary>
    /// Live survival/creative world ZDO scanner for `/dr capture &lt;name&gt; [gauntlet|siege|derby]`
    /// and the [F8] "Capture Nearby Course" workflow. Reads vanilla sign ZDO text via ZDOVars.s_text,
    /// strips recognized '#' marker signs from #Pieces via CourseSignTagParser, validates with
    /// CourseValidationEngine, persists .blueprint + .traps.json under
    /// BepInEx/config/ValheimDeathrun/CustomCourses/, and provides bounded GZip helpers for
    /// DR_CustomCourseSync. Never uses Queue&lt;T&gt; or ZNet.IsDedicated().
    /// </summary>
    public static class DeathrunCourseCaptureService
    {
        public const float MinHorizontalOffset = CourseValidationEngine.MinCoordinateBound;
        public const float MaxHorizontalOffset = CourseValidationEngine.MaxCoordinateBound;
        public const float MinVerticalOffset = -15f;
        public const float MaxVerticalOffset = 45f;
        public const float SkyArenaAltitudeThresholdY = 5400f;
        public const int MaxDecompressedBytes = 262144;

        private static readonly int[] CrossModExcludedZdoHashes =
        {
            // ValheimDeathrun (dr_*)
            DeathrunZdoKeys.CoursePiece.GetStableHashCode(),
            DeathrunZdoKeys.BarricadePiece.GetStableHashCode(),
            DeathrunZdoKeys.CourseInstanceId.GetStableHashCode(),
            DeathrunZdoKeys.TrapId.GetStableHashCode(),
            DeathrunZdoKeys.DerbyTile.GetStableHashCode(),
            DeathrunZdoKeys.BasaltPad.GetStableHashCode(),
            DeathrunZdoKeys.CatapultDuel.GetStableHashCode(),
            // ValheimFlood (vf_*)
            "vf_round_piece".GetStableHashCode(),
            "vf_basin_static".GetStableHashCode(),
            "vf_dock_scaffold".GetStableHashCode(),
            "vf_raft_piece".GetStableHashCode(),
            "vf_ship_catapult".GetStableHashCode(),
            // ValheimPropHunt (ph_*)
            "ph_arena_tag".GetStableHashCode(),
            "ph_arena_piece".GetStableHashCode(),
            "ph_prop_piece".GetStableHashCode(),
            "ph_role".GetStableHashCode(),
            // ValheimTTT (ttt_*)
            "ttt_arena".GetStableHashCode(),
            "ttt_arena_piece".GetStableHashCode(),
            "ttt_round_piece".GetStableHashCode(),
            "ttt_role".GetStableHashCode()
        };

        public static bool TryParseModeToken(string token, out DeathrunGameMode mode)
        {
            mode = DeathrunGameMode.LokisGauntlet;
            if (string.IsNullOrWhiteSpace(token))
            {
                return true;
            }

            string normalized = token.Trim().ToLowerInvariant();
            switch (normalized)
            {
                case "gauntlet":
                case "lokisgauntlet":
                case "loki":
                case "deathrun":
                    mode = DeathrunGameMode.LokisGauntlet;
                    return true;

                case "siege":
                case "draugrsiege":
                case "draugr":
                case "holdout":
                    mode = DeathrunGameMode.DraugrSiege;
                    return true;

                case "derby":
                case "knockbackderby":
                case "skate":
                    mode = DeathrunGameMode.KnockbackDerby;
                    return true;

                default:
                    return false;
            }
        }

        public static bool TryCaptureNearbyCourse(
            string rawName,
            string modeToken,
            out string savedBlueprintPath,
            out string savedSidecarPath,
            out string statusMessage)
        {
            savedBlueprintPath = string.Empty;
            savedSidecarPath = string.Empty;

            if (!TryParseModeToken(modeToken, out DeathrunGameMode mode))
            {
                statusMessage = $"Unknown mode '{modeToken}'. Expected gauntlet, siege, or derby.";
                return false;
            }

            return TryCaptureNearbyCourse(rawName, mode, out savedBlueprintPath, out savedSidecarPath, out statusMessage);
        }

        public static bool TryCaptureNearbyCourse(
            string rawName,
            DeathrunGameMode mode,
            out string savedBlueprintPath,
            out string savedSidecarPath,
            out string statusMessage)
        {
            savedBlueprintPath = string.Empty;
            savedSidecarPath = string.Empty;
            statusMessage = string.Empty;

            Player local = Player.m_localPlayer;
            if (local == null)
            {
                statusMessage = "Cannot capture course: no local player is spawned.";
                return false;
            }

            Vector3 center = local.transform.position;
            if (center.y >= SkyArenaAltitudeThresholdY)
            {
                statusMessage = "Cannot capture course while inside a Sky Arena (Y >= 5400m). Return to the main world first.";
                return false;
            }

            if (DeathrunCrossModMutex.IsOwnedByDeathrun())
            {
                statusMessage = "Cannot capture course while a ValheimDeathrun match is active.";
                return false;
            }

            if (ZDOMan.instance == null || ZDOMan.instance.m_objectsByID == null || ZNetScene.instance == null)
            {
                statusMessage = "Cannot capture course: world ZDOMan or ZNetScene is not ready.";
                return false;
            }

            string courseName = DeathrunCourseManager.SanitizeCourseFileKey(rawName);
            string creatorName = !string.IsNullOrWhiteSpace(local.GetPlayerName())
                ? local.GetPlayerName().Trim()
                : "VikingBuilder";

            var capturedPieces = new List<CapturedPieceInput>(128);
            var capturedSigns = new List<CapturedSignTagInput>(32);
            var prefabNameCache = new Dictionary<int, string>();
            var prefabPieceAllowedCache = new Dictionary<int, bool>();

            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo == null || !zdo.IsValid())
                {
                    continue;
                }

                Vector3 pos = zdo.GetPosition();
                float relX = pos.x - center.x;
                float relY = pos.y - center.y;
                float relZ = pos.z - center.z;

                if (relX < MinHorizontalOffset || relX > MaxHorizontalOffset ||
                    relZ < MinHorizontalOffset || relZ > MaxHorizontalOffset ||
                    relY < MinVerticalOffset || relY > MaxVerticalOffset)
                {
                    continue;
                }

                if (HasExcludedCrossModTag(zdo))
                {
                    continue;
                }

                int prefabHash = zdo.GetPrefab();
                if (prefabHash == 0)
                {
                    continue;
                }

                if (!prefabNameCache.TryGetValue(prefabHash, out string prefabName))
                {
                    GameObject prefab = ZNetScene.instance.GetPrefab(prefabHash);
                    prefabName = prefab != null ? CleanPrefabName(prefab.name) : string.Empty;
                    prefabNameCache[prefabHash] = prefabName;
                    prefabPieceAllowedCache[prefabHash] = IsAllowedBuildPiecePrefab(prefab, prefabName);
                }

                if (string.IsNullOrEmpty(prefabName))
                {
                    continue;
                }

                Quaternion rot = zdo.GetRotation();

                // Read vanilla sign text directly from ZDOVars.s_text so distant signs outside LOD still parse cleanly.
                if (IsSignPrefabName(prefabName))
                {
                    string signText = zdo.GetString(ZDOVars.s_text, string.Empty);
                    if (CourseSignTagParser.IsRecognizedMarkerSignText(signText))
                    {
                        capturedSigns.Add(new CapturedSignTagInput
                        {
                            Text = signText,
                            RelX = relX,
                            RelY = relY,
                            RelZ = relZ,
                            YawDeg = rot.eulerAngles.y
                        });
                        continue;
                    }
                }

                if (!prefabPieceAllowedCache.TryGetValue(prefabHash, out bool allowed) || !allowed)
                {
                    continue;
                }

                capturedPieces.Add(new CapturedPieceInput
                {
                    Prefab = prefabName,
                    RelX = relX,
                    RelY = relY,
                    RelZ = relZ,
                    RotX = rot.x,
                    RotY = rot.y,
                    RotZ = rot.z,
                    RotW = rot.w
                });
            }

            if (!CourseSignTagParser.ParseSignTags(courseName, mode, capturedSigns, out CourseSidecarData sidecar, out List<string> tagErrors))
            {
                statusMessage = FormatValidationFailure(courseName, "sign tag parsing failed", tagErrors);
                Jotunn.Logger.LogWarning("[ValheimDeathrun.Capture] " + statusMessage);
                return false;
            }

            string blueprintText = CourseSignTagParser.SerializeBlueprint(courseName, creatorName, capturedPieces);
            string sidecarJson = CourseSignTagParser.SerializeSidecarJson(sidecar);
            ParsedBlueprint parsedBp = CourseValidationEngine.ParseBlueprint(blueprintText, courseName);

            if (!CourseValidationEngine.ValidateCourse(parsedBp, sidecar, out List<string> validationErrors))
            {
                statusMessage = FormatValidationFailure(courseName, "course validation failed", validationErrors);
                Jotunn.Logger.LogWarning("[ValheimDeathrun.Capture] " + statusMessage);
                return false;
            }

            try
            {
                string customDir = DeathrunCourseManager.CustomCoursesDirectory;
                Directory.CreateDirectory(customDir);

                savedBlueprintPath = Path.Combine(customDir, courseName + ".blueprint");
                savedSidecarPath = Path.Combine(customDir, courseName + ".traps.json");

                WriteAllTextAtomicUtf8NoBom(savedBlueprintPath, blueprintText);
                WriteAllTextAtomicUtf8NoBom(savedSidecarPath, sidecarJson);
            }
            catch (Exception ex)
            {
                statusMessage = $"Failed to write captured course '{courseName}': {ex.Message}";
                Jotunn.Logger.LogError("[ValheimDeathrun.Capture] " + statusMessage);
                return false;
            }

            statusMessage =
                $"Captured custom {mode} course '{courseName}' ({capturedPieces.Count} pieces, {capturedSigns.Count} marker sign(s), {sidecar.Traps.Count} trap(s)).";
            Jotunn.Logger.LogInfo($"[ValheimDeathrun.Capture] {statusMessage} -> {savedBlueprintPath}");
            return true;
        }

        public static byte[] CompressGzip(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return Array.Empty<byte>();
            }

            byte[] utf8 = Encoding.UTF8.GetBytes(text);
            using (var outStream = new MemoryStream())
            {
                using (var gzip = new GZipStream(outStream, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
                {
                    gzip.Write(utf8, 0, utf8.Length);
                }

                return outStream.ToArray();
            }
        }

        public static bool TryDecompressGzip(byte[] gzipBytes, out string text)
        {
            text = string.Empty;
            if (gzipBytes == null || gzipBytes.Length == 0)
            {
                return false;
            }

            try
            {
                using (var inStream = new MemoryStream(gzipBytes, writable: false))
                using (var gzip = new GZipStream(inStream, CompressionMode.Decompress))
                using (var outStream = new MemoryStream())
                {
                    var buffer = new byte[4096];
                    int totalRead = 0;
                    int read;
                    while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        totalRead += read;
                        if (totalRead > MaxDecompressedBytes)
                        {
                            Jotunn.Logger.LogWarning(
                                $"[ValheimDeathrun.Capture] Rejected custom course payload exceeding {MaxDecompressedBytes} bytes decompressed.");
                            return false;
                        }

                        outStream.Write(buffer, 0, read);
                    }

                    text = Encoding.UTF8.GetString(outStream.GetBuffer(), 0, (int)outStream.Length);
                    return !string.IsNullOrWhiteSpace(text);
                }
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.Capture] Failed to decompress custom course payload: {ex.Message}");
                text = string.Empty;
                return false;
            }
        }

        private static bool HasExcludedCrossModTag(ZDO zdo)
        {
            for (int i = 0; i < CrossModExcludedZdoHashes.Length; i++)
            {
                int hash = CrossModExcludedZdoHashes[i];
                if (zdo.GetBool(hash, false) || zdo.GetInt(hash, 0) != 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsSignPrefabName(string prefabName)
        {
            return string.Equals(prefabName, "sign", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(prefabName, "sign_notext", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsAllowedBuildPiecePrefab(GameObject prefab, string prefabName)
        {
            if (prefab == null || string.IsNullOrWhiteSpace(prefabName))
            {
                return false;
            }

            if (CourseValidationEngine.IsPrefabDisallowed(prefabName))
            {
                return false;
            }

            if (prefab.GetComponentInChildren<Player>(true) != null ||
                prefab.GetComponentInChildren<Character>(true) != null ||
                prefab.GetComponentInChildren<BaseAI>(true) != null ||
                prefab.GetComponentInChildren<TeleportWorld>(true) != null ||
                prefab.GetComponentInChildren<PrivateArea>(true) != null ||
                prefab.GetComponentInChildren<TombStone>(true) != null ||
                prefab.GetComponentInChildren<ItemDrop>(true) != null ||
                prefab.GetComponentInChildren<CreatureSpawner>(true) != null ||
                prefab.GetComponentInChildren<SpawnArea>(true) != null ||
                prefab.GetComponentInChildren<Ship>(true) != null)
            {
                return false;
            }

            return prefab.GetComponentInChildren<Piece>(true) != null;
        }

        private static string CleanPrefabName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName))
            {
                return string.Empty;
            }

            string trimmed = rawName.Trim();
            int cloneIdx = trimmed.IndexOf("(Clone)", StringComparison.OrdinalIgnoreCase);
            if (cloneIdx >= 0)
            {
                trimmed = trimmed.Substring(0, cloneIdx).Trim();
            }

            return trimmed;
        }

        private static void WriteAllTextAtomicUtf8NoBom(string filePath, string content)
        {
            string tmpPath = filePath + ".tmp";
            File.WriteAllText(tmpPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }

            File.Move(tmpPath, filePath);
        }

        private static string FormatValidationFailure(string courseName, string phase, List<string> errors)
        {
            var sb = new StringBuilder();
            sb.Append("Capture '");
            sb.Append(courseName);
            sb.Append("' ");
            sb.Append(phase);
            if (errors != null && errors.Count > 0)
            {
                int shown = Math.Min(3, errors.Count);
                sb.Append(": ");
                for (int i = 0; i < shown; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(" | ");
                    }

                    sb.Append(errors[i]);
                }
            }

            return sb.ToString();
        }
    }
}
