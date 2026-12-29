using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ValheimDeathrun.Core
{
    /// <summary>
    /// Raw sign ZDO text &amp; course-relative coordinates scanned by DeathrunCourseCaptureService.
    /// Pure C# (zero UnityEngine/BepInEx references).
    /// </summary>
    public sealed class CapturedSignTagInput
    {
        public string Text { get; set; } = string.Empty;
        public float RelX { get; set; }
        public float RelY { get; set; }
        public float RelZ { get; set; }
        public float YawDeg { get; set; }
    }

    /// <summary>
    /// Raw building piece captured from the live Valheim world for PlanBuild .blueprint export.
    /// </summary>
    public sealed class CapturedPieceInput
    {
        public string Prefab { get; set; } = string.Empty;
        public float RelX { get; set; }
        public float RelY { get; set; }
        public float RelZ { get; set; }
        public float RotX { get; set; }
        public float RotY { get; set; }
        public float RotZ { get; set; }
        public float RotW { get; set; } = 1f;
    }

    /// <summary>
    /// Pure-C# zero-JSON sign tagging parser &amp; serializer for /dr capture custom courses.
    /// Grammar:
    ///   #runner, #loki, #portal, #extract, #spectator, #siegespawn,
    ///   #lever:&lt;id&gt;:&lt;Archetype&gt;[:snow][:once], #trap:&lt;id&gt;[:&lt;radius&gt;],
    ///   #grapple[:&lt;id&gt;], #cp:&lt;n&gt;, #wp:&lt;n&gt;, #ice:&lt;hx&gt;:&lt;hz&gt;.
    /// Never allocates Queue&lt;T&gt;.
    /// </summary>
    public static class CourseSignTagParser
    {
        private sealed class LeverTagRecord
        {
            public string TrapId;
            public TrapArchetype Archetype;
            public Vec3Data Offset;
            public bool UseSnowRoller;
            public bool SingleUsePerRound;
        }

        private sealed class TrapTagRecord
        {
            public string TrapId;
            public Vec3Data Offset;
            public float TriggerRadius;
        }

        public static bool IsRecognizedMarkerSignText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            string trimmed = text.Trim();
            if (trimmed[0] != '#')
            {
                return false;
            }

            int colonIdx = trimmed.IndexOf(':');
            string head = (colonIdx >= 0 ? trimmed.Substring(0, colonIdx) : trimmed).Trim().ToLowerInvariant();

            switch (head)
            {
                case "#runner":
                case "#loki":
                case "#portal":
                case "#extract":
                case "#spectator":
                case "#siegespawn":
                    return colonIdx < 0;
                case "#grapple":
                    return true;
                case "#lever":
                case "#trap":
                case "#cp":
                case "#wp":
                case "#ice":
                    return colonIdx > 0;
                default:
                    return false;
            }
        }

        public static bool ParseSignTags(
            string courseName,
            DeathrunGameMode mode,
            IReadOnlyList<CapturedSignTagInput> signs,
            out CourseSidecarData sidecar,
            out List<string> errors)
        {
            errors = new List<string>();
            string cleanName = string.IsNullOrWhiteSpace(courseName) ? "CustomCourse" : courseName.Trim();

            sidecar = new CourseSidecarData
            {
                CourseName = cleanName,
                Mode = mode,
                SpectatorOffset = new Vec3Data(0f, 14f, 0f)
            };

            if (!Enum.IsDefined(typeof(DeathrunGameMode), mode))
            {
                errors.Add($"Unsupported DeathrunGameMode '{mode}'.");
            }

            bool hasRunner = false;
            bool hasLoki = false;
            bool hasPortal = false;
            bool hasExtract = false;

            var leversById = new Dictionary<string, LeverTagRecord>(StringComparer.OrdinalIgnoreCase);
            var leverOrder = new List<string>();
            var trapsById = new Dictionary<string, TrapTagRecord>(StringComparer.OrdinalIgnoreCase);
            var checkpointsByIndex = new Dictionary<int, CheckpointDef>();
            var waypointsByIndex = new Dictionary<int, Vec3Data>();
            int autoGrappleIndex = 0;

            if (signs != null)
            {
                for (int i = 0; i < signs.Count; i++)
                {
                    CapturedSignTagInput sign = signs[i];
                    if (sign == null || !IsRecognizedMarkerSignText(sign.Text))
                    {
                        continue;
                    }

                    string raw = sign.Text.Trim();
                    var pos = new Vec3Data(sign.RelX, sign.RelY, sign.RelZ);
                    if (!pos.IsFinite())
                    {
                        errors.Add($"Marker sign '{raw}' has non-finite coordinates.");
                        continue;
                    }

                    string[] parts = raw.Split(':');
                    string head = parts[0].Trim().ToLowerInvariant();

                    switch (head)
                    {
                        case "#runner":
                            sidecar.RunnerSpawn = pos;
                            hasRunner = true;
                            break;

                        case "#loki":
                            sidecar.LokiSpawn = pos;
                            hasLoki = true;
                            break;

                        case "#portal":
                            sidecar.PortalOffset = pos;
                            hasPortal = true;
                            break;

                        case "#extract":
                            sidecar.ExtractionOffset = pos;
                            hasExtract = true;
                            break;

                        case "#spectator":
                            sidecar.SpectatorOffset = pos;
                            break;

                        case "#siegespawn":
                            sidecar.SiegeSpawnPoints.Add(pos);
                            break;

                        case "#grapple":
                        {
                            string anchorId = parts.Length >= 2 && !string.IsNullOrWhiteSpace(parts[1])
                                ? parts[1].Trim()
                                : "grapple_" + (++autoGrappleIndex).ToString(CultureInfo.InvariantCulture);

                            sidecar.GrappleAnchors.Add(new GrappleAnchorDef
                            {
                                AnchorId = anchorId,
                                Offset = pos,
                                PullForce = 18f,
                                MaxLength = 24f
                            });
                            break;
                        }

                        case "#lever":
                        {
                            if (parts.Length < 3 || string.IsNullOrWhiteSpace(parts[1]) || string.IsNullOrWhiteSpace(parts[2]))
                            {
                                errors.Add($"Malformed lever tag '{raw}': expected '#lever:<id>:<Archetype>[:snow][:once]'.");
                                break;
                            }

                            string id = parts[1].Trim();
                            string archText = parts[2].Trim();
                            if (!Enum.TryParse(archText, true, out TrapArchetype archetype) ||
                                !Enum.IsDefined(typeof(TrapArchetype), archetype))
                            {
                                errors.Add($"Invalid TrapArchetype '{archText}' in tag '{raw}'.");
                                break;
                            }

                            if (leversById.ContainsKey(id))
                            {
                                errors.Add($"Duplicate #lever id '{id}'.");
                                break;
                            }

                            bool useSnow = false;
                            bool singleUse = false;
                            for (int p = 3; p < parts.Length; p++)
                            {
                                string flag = parts[p].Trim().ToLowerInvariant();
                                if (flag == "snow")
                                {
                                    useSnow = true;
                                }
                                else if (flag == "once" || flag == "singleuse")
                                {
                                    singleUse = true;
                                }
                                else if (!string.IsNullOrEmpty(flag))
                                {
                                    errors.Add($"Unknown modifier ':{flag}' in lever tag '{raw}'.");
                                }
                            }

                            leversById[id] = new LeverTagRecord
                            {
                                TrapId = id,
                                Archetype = archetype,
                                Offset = pos,
                                UseSnowRoller = useSnow,
                                SingleUsePerRound = singleUse
                            };
                            leverOrder.Add(id);
                            break;
                        }

                        case "#trap":
                        {
                            if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[1]))
                            {
                                errors.Add($"Malformed trap tag '{raw}': expected '#trap:<id>[:<radius>]'.");
                                break;
                            }

                            string id = parts[1].Trim();
                            if (trapsById.ContainsKey(id))
                            {
                                errors.Add($"Duplicate #trap id '{id}'.");
                                break;
                            }

                            float radius = 4.5f;
                            if (parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2]))
                            {
                                if (!TryParsePositiveFloat(parts[2], out radius))
                                {
                                    errors.Add($"Invalid radius '{parts[2]}' in trap tag '{raw}'; must be > 0.");
                                    break;
                                }
                            }

                            trapsById[id] = new TrapTagRecord
                            {
                                TrapId = id,
                                Offset = pos,
                                TriggerRadius = radius
                            };
                            break;
                        }

                        case "#cp":
                        {
                            if (parts.Length < 2 || !TryParseNonNegativeInt(parts[1], out int cpIndex))
                            {
                                errors.Add($"Malformed checkpoint tag '{raw}': expected '#cp:<n>' with non-negative integer n.");
                                break;
                            }

                            if (checkpointsByIndex.ContainsKey(cpIndex))
                            {
                                errors.Add($"Duplicate checkpoint index '#cp:{cpIndex}'.");
                                break;
                            }

                            checkpointsByIndex[cpIndex] = new CheckpointDef
                            {
                                CheckpointIndex = cpIndex,
                                Offset = pos,
                                Radius = 4.0f
                            };
                            break;
                        }

                        case "#wp":
                        {
                            if (parts.Length < 2 || !TryParseNonNegativeInt(parts[1], out int wpIndex))
                            {
                                errors.Add($"Malformed waypoint tag '{raw}': expected '#wp:<n>' with non-negative integer n.");
                                break;
                            }

                            if (waypointsByIndex.ContainsKey(wpIndex))
                            {
                                errors.Add($"Duplicate waypoint index '#wp:{wpIndex}'.");
                                break;
                            }

                            waypointsByIndex[wpIndex] = pos;
                            break;
                        }

                        case "#ice":
                        {
                            if (parts.Length < 3 ||
                                !TryParsePositiveFloat(parts[1], out float hx) ||
                                !TryParsePositiveFloat(parts[2], out float hz))
                            {
                                errors.Add($"Malformed ice zone tag '{raw}': expected '#ice:<hx>:<hz>' with positive floats.");
                                break;
                            }

                            sidecar.IceZones.Add(new IceZoneDef
                            {
                                CenterOffset = pos,
                                HalfExtents = new Vec3Data(hx, 2.0f, hz)
                            });
                            break;
                        }
                    }
                }
            }

            // Pair #lever:<id> with #trap:<id>
            for (int i = 0; i < leverOrder.Count; i++)
            {
                string id = leverOrder[i];
                LeverTagRecord lever = leversById[id];
                if (!trapsById.TryGetValue(id, out TrapTagRecord trap))
                {
                    errors.Add($"Unpaired #lever:{id}:{lever.Archetype} — missing matching #trap:{id} sign.");
                    continue;
                }

                sidecar.Traps.Add(new TrapStationDef
                {
                    TrapId = lever.TrapId,
                    DisplayName = lever.TrapId + " (" + lever.Archetype + ")",
                    Archetype = lever.Archetype,
                    LeverOffset = lever.Offset,
                    EffectOffset = trap.Offset,
                    TriggerRadius = trap.TriggerRadius,
                    TelegraphSec = lever.Archetype == TrapArchetype.ThorObliteratorStrike ? 1.2f : 0.5f,
                    ActiveDurationSec = 4.0f,
                    CooldownSec = 12.0f,
                    SingleUsePerRound = lever.SingleUsePerRound,
                    UseSnowRoller = lever.UseSnowRoller
                });
            }

            foreach (KeyValuePair<string, TrapTagRecord> kv in trapsById)
            {
                if (!leversById.ContainsKey(kv.Key))
                {
                    errors.Add($"Unpaired #trap:{kv.Key} — missing matching #lever:{kv.Key}:<Archetype> sign.");
                }
            }

            // Sort checkpoints ascending by CheckpointIndex
            if (checkpointsByIndex.Count > 0)
            {
                var cpKeys = new List<int>(checkpointsByIndex.Keys);
                cpKeys.Sort();
                for (int i = 0; i < cpKeys.Count; i++)
                {
                    sidecar.Checkpoints.Add(checkpointsByIndex[cpKeys[i]]);
                }
            }

            // Sort waypoints ascending by index
            if (waypointsByIndex.Count > 0)
            {
                var wpKeys = new List<int>(waypointsByIndex.Keys);
                wpKeys.Sort();
                for (int i = 0; i < wpKeys.Count; i++)
                {
                    sidecar.Waypoints.Add(waypointsByIndex[wpKeys[i]]);
                }
            }

            // Mode-specific required markers
            if (mode == DeathrunGameMode.LokisGauntlet)
            {
                if (!hasRunner)
                {
                    errors.Add("LokisGauntlet capture requires a '#runner' spawn sign.");
                }

                if (!hasLoki)
                {
                    errors.Add("LokisGauntlet capture requires a '#loki' spawn sign.");
                }

                if (!hasPortal)
                {
                    errors.Add("LokisGauntlet capture requires a '#portal' Valhalla end-portal sign.");
                }

                if (sidecar.Traps.Count == 0)
                {
                    errors.Add("LokisGauntlet capture requires at least 1 paired #lever:<id>:<Archetype> + #trap:<id>.");
                }
            }
            else if (mode == DeathrunGameMode.DraugrSiege)
            {
                if (!hasRunner)
                {
                    errors.Add("DraugrSiege capture requires a '#runner' survivor spawn sign.");
                }

                if (!hasExtract)
                {
                    errors.Add("DraugrSiege capture requires an '#extract' Valkyrie extraction sign.");
                }

                if (sidecar.SiegeSpawnPoints.Count == 0)
                {
                    errors.Add("DraugrSiege capture requires at least 1 '#siegespawn' undead spawn sign.");
                }
            }

            return errors.Count == 0;
        }

        public static string SerializeBlueprint(
            string courseName,
            string creator,
            IReadOnlyList<CapturedPieceInput> pieces)
        {
            var sb = new StringBuilder(4096);
            sb.Append("#Name:");
            sb.Append(string.IsNullOrWhiteSpace(courseName) ? "CustomCourse" : courseName.Trim());
            sb.Append('\n');
            sb.Append("#Creator:");
            sb.Append(string.IsNullOrWhiteSpace(creator) ? "VikingBuilder" : creator.Trim());
            sb.Append('\n');
            sb.Append("#Description:Captured with ValheimDeathrun /dr capture\n");
            sb.Append("#Pieces\n");

            if (pieces != null)
            {
                for (int i = 0; i < pieces.Count; i++)
                {
                    CapturedPieceInput p = pieces[i];
                    if (p == null || string.IsNullOrWhiteSpace(p.Prefab))
                    {
                        continue;
                    }

                    sb.Append(p.Prefab.Trim());
                    sb.Append(";;");
                    sb.Append(FormatFloat(p.RelX));
                    sb.Append(';');
                    sb.Append(FormatFloat(p.RelY));
                    sb.Append(';');
                    sb.Append(FormatFloat(p.RelZ));
                    sb.Append(';');
                    sb.Append(FormatFloat(p.RotX));
                    sb.Append(';');
                    sb.Append(FormatFloat(p.RotY));
                    sb.Append(';');
                    sb.Append(FormatFloat(p.RotZ));
                    sb.Append(';');
                    sb.Append(FormatFloat(p.RotW));
                    sb.Append('\n');
                }
            }

            return sb.ToString();
        }

        public static string SerializeSidecarJson(CourseSidecarData sidecar)
        {
            CourseSidecarData data = sidecar ?? new CourseSidecarData();
            var sb = new StringBuilder(2048);
            sb.Append("{\n");
            sb.Append("  \"CourseName\": ");
            DeathrunMiniJson.WriteEscapedString(sb, data.CourseName ?? string.Empty);
            sb.Append(",\n");
            sb.Append("  \"Mode\": ");
            DeathrunMiniJson.WriteEscapedString(sb, data.Mode.ToString());
            sb.Append(",\n");

            AppendVec3Property(sb, "RunnerSpawn", data.RunnerSpawn, true);
            AppendVec3Property(sb, "LokiSpawn", data.LokiSpawn, true);
            AppendVec3Property(sb, "PortalOffset", data.PortalOffset, true);
            AppendVec3Property(sb, "ExtractionOffset", data.ExtractionOffset, true);
            AppendVec3Property(sb, "SpectatorOffset", data.SpectatorOffset, true);

            // Traps
            sb.Append("  \"Traps\": [");
            if (data.Traps != null && data.Traps.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < data.Traps.Count; i++)
                {
                    TrapStationDef t = data.Traps[i];
                    sb.Append("    {\n");
                    sb.Append("      \"TrapId\": ");
                    DeathrunMiniJson.WriteEscapedString(sb, t.TrapId ?? string.Empty);
                    sb.Append(",\n");
                    sb.Append("      \"DisplayName\": ");
                    DeathrunMiniJson.WriteEscapedString(sb, t.DisplayName ?? string.Empty);
                    sb.Append(",\n");
                    sb.Append("      \"Archetype\": ");
                    DeathrunMiniJson.WriteEscapedString(sb, t.Archetype.ToString());
                    sb.Append(",\n");
                    sb.Append("      \"LeverOffset\": ");
                    AppendVec3Object(sb, t.LeverOffset);
                    sb.Append(",\n");
                    sb.Append("      \"EffectOffset\": ");
                    AppendVec3Object(sb, t.EffectOffset);
                    sb.Append(",\n");
                    sb.Append("      \"TriggerRadius\": ");
                    sb.Append(FormatFloat(t.TriggerRadius));
                    sb.Append(",\n");
                    sb.Append("      \"TelegraphSec\": ");
                    sb.Append(FormatFloat(t.TelegraphSec));
                    sb.Append(",\n");
                    sb.Append("      \"ActiveDurationSec\": ");
                    sb.Append(FormatFloat(t.ActiveDurationSec));
                    sb.Append(",\n");
                    sb.Append("      \"CooldownSec\": ");
                    sb.Append(FormatFloat(t.CooldownSec));
                    sb.Append(",\n");
                    sb.Append("      \"SingleUsePerRound\": ");
                    sb.Append(t.SingleUsePerRound ? "true" : "false");
                    sb.Append(",\n");
                    sb.Append("      \"UseSnowRoller\": ");
                    sb.Append(t.UseSnowRoller ? "true" : "false");
                    sb.Append("\n    }");
                    if (i < data.Traps.Count - 1) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append("  ");
            }
            sb.Append("],\n");

            // GrappleAnchors
            sb.Append("  \"GrappleAnchors\": [");
            if (data.GrappleAnchors != null && data.GrappleAnchors.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < data.GrappleAnchors.Count; i++)
                {
                    GrappleAnchorDef g = data.GrappleAnchors[i];
                    sb.Append("    { \"AnchorId\": ");
                    DeathrunMiniJson.WriteEscapedString(sb, g.AnchorId ?? string.Empty);
                    sb.Append(", \"Offset\": ");
                    AppendVec3Object(sb, g.Offset);
                    sb.Append(", \"PullForce\": ");
                    sb.Append(FormatFloat(g.PullForce));
                    sb.Append(", \"MaxLength\": ");
                    sb.Append(FormatFloat(g.MaxLength));
                    sb.Append(" }");
                    if (i < data.GrappleAnchors.Count - 1) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append("  ");
            }
            sb.Append("],\n");

            // IceZones
            sb.Append("  \"IceZones\": [");
            if (data.IceZones != null && data.IceZones.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < data.IceZones.Count; i++)
                {
                    IceZoneDef z = data.IceZones[i];
                    sb.Append("    { \"CenterOffset\": ");
                    AppendVec3Object(sb, z.CenterOffset);
                    sb.Append(", \"HalfExtents\": ");
                    AppendVec3Object(sb, z.HalfExtents);
                    sb.Append(" }");
                    if (i < data.IceZones.Count - 1) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append("  ");
            }
            sb.Append("],\n");

            // Checkpoints
            sb.Append("  \"Checkpoints\": [");
            if (data.Checkpoints != null && data.Checkpoints.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < data.Checkpoints.Count; i++)
                {
                    CheckpointDef cp = data.Checkpoints[i];
                    sb.Append("    { \"CheckpointIndex\": ");
                    sb.Append(cp.CheckpointIndex.ToString(CultureInfo.InvariantCulture));
                    sb.Append(", \"Offset\": ");
                    AppendVec3Object(sb, cp.Offset);
                    sb.Append(", \"Radius\": ");
                    sb.Append(FormatFloat(cp.Radius));
                    sb.Append(" }");
                    if (i < data.Checkpoints.Count - 1) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append("  ");
            }
            sb.Append("],\n");

            // Waypoints
            sb.Append("  \"Waypoints\": [");
            if (data.Waypoints != null && data.Waypoints.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < data.Waypoints.Count; i++)
                {
                    sb.Append("    ");
                    AppendVec3Object(sb, data.Waypoints[i]);
                    if (i < data.Waypoints.Count - 1) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append("  ");
            }
            sb.Append("],\n");

            // SiegeSpawnPoints
            sb.Append("  \"SiegeSpawnPoints\": [");
            if (data.SiegeSpawnPoints != null && data.SiegeSpawnPoints.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < data.SiegeSpawnPoints.Count; i++)
                {
                    sb.Append("    ");
                    AppendVec3Object(sb, data.SiegeSpawnPoints[i]);
                    if (i < data.SiegeSpawnPoints.Count - 1) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append("  ");
            }
            sb.Append("]\n}\n");

            return sb.ToString();
        }

        private static void AppendVec3Property(StringBuilder sb, string name, Vec3Data v, bool trailingComma)
        {
            sb.Append("  \"");
            sb.Append(name);
            sb.Append("\": ");
            AppendVec3Object(sb, v);
            if (trailingComma) sb.Append(',');
            sb.Append('\n');
        }

        private static void AppendVec3Object(StringBuilder sb, Vec3Data v)
        {
            sb.Append("{ \"X\": ");
            sb.Append(FormatFloat(v.X));
            sb.Append(", \"Y\": ");
            sb.Append(FormatFloat(v.Y));
            sb.Append(", \"Z\": ");
            sb.Append(FormatFloat(v.Z));
            sb.Append(" }");
        }

        private static string FormatFloat(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v))
            {
                return "0";
            }

            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }

        private static bool TryParsePositiveFloat(string token, out float value)
        {
            value = 0f;
            if (string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            return float.TryParse(
                       token.Trim(),
                       NumberStyles.Float | NumberStyles.AllowLeadingSign,
                       CultureInfo.InvariantCulture,
                       out value) &&
                   !float.IsNaN(value) &&
                   !float.IsInfinity(value) &&
                   value > 0f;
        }

        private static bool TryParseNonNegativeInt(string token, out int value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            return int.TryParse(
                       token.Trim(),
                       NumberStyles.Integer,
                       CultureInfo.InvariantCulture,
                       out value) &&
                   value >= 0;
        }
    }
}
