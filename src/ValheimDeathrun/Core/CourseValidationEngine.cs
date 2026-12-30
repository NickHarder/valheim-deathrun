using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ValheimDeathrun.Core
{
    public sealed class BlueprintPieceRow
    {
        public string PrefabName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public float PosX { get; set; }
        public float PosY { get; set; }
        public float PosZ { get; set; }
        public float RotX { get; set; }
        public float RotY { get; set; }
        public float RotZ { get; set; }
        public float RotW { get; set; } = 1f;
    }

    public sealed class ParsedBlueprint
    {
        public string Name { get; set; } = string.Empty;
        public string Creator { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public List<BlueprintPieceRow> Pieces { get; set; } = new List<BlueprintPieceRow>();
    }

    /// <summary>
    /// Pure-C# blueprint parser, .traps.json sidecar parser, and structural course validator.
    /// Zero UnityEngine / BepInEx / assembly_valheim dependencies so it runs cleanly under net8.0 unit tests.
    /// </summary>
    public static class CourseValidationEngine
    {
        public const int MinPieceCount = 15;
        public const float MinCoordinateBound = -60f;
        public const float MaxCoordinateBound = 60f;

        private static readonly HashSet<string> DisallowedExactPrefabs =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Player",
                "TombStone",
                "Valkyrie",
                "Eikthyr",
                "gd_king",
                "Bonemass",
                "Dragon",
                "GoblinKing",
                "SeekerQueen",
                "Fader",
                "Haldor",
                "Hildir",
                "BogWitch",
                "LocationProxy",
                "TerrainComp",
                "ZoneCtrl",
                "BossStone_Eikthyr",
                "BossStone_TheElder",
                "BossStone_Bonemass",
                "BossStone_DragonQueen",
                "BossStone_Yagluth",
                "BossStone_TheQueen",
                "BossStone_Fader"
            };

        private static readonly string[] DisallowedPrefabPrefixes =
        {
            "Spawner_",
            "dungeon_",
            "MineRock",
            "Vegvisir"
        };

        public static bool IsPrefabDisallowed(string prefabName)
        {
            if (string.IsNullOrWhiteSpace(prefabName))
            {
                return true;
            }

            string trimmed = prefabName.Trim();
            if (DisallowedExactPrefabs.Contains(trimmed))
            {
                return true;
            }

            for (int i = 0; i < DisallowedPrefabPrefixes.Length; i++)
            {
                if (trimmed.StartsWith(DisallowedPrefabPrefixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public static ParsedBlueprint ParseBlueprint(string text, string fallbackName = "UnnamedCourse")
        {
            var result = new ParsedBlueprint
            {
                Name = string.IsNullOrWhiteSpace(fallbackName) ? "UnnamedCourse" : fallbackName.Trim()
            };

            if (string.IsNullOrWhiteSpace(text))
            {
                return result;
            }

            bool inPiecesSection = false;
            bool inIgnoredSection = false;

            using (var reader = new StringReader(text))
            {
                string rawLine;
                while ((rawLine = reader.ReadLine()) != null)
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (line[0] == '#')
                    {
                        if (line.StartsWith("#Name:", StringComparison.OrdinalIgnoreCase))
                        {
                            string val = line.Substring("#Name:".Length).Trim();
                            if (!string.IsNullOrEmpty(val))
                            {
                                result.Name = val;
                            }
                        }
                        else if (line.StartsWith("#Creator:", StringComparison.OrdinalIgnoreCase))
                        {
                            result.Creator = line.Substring("#Creator:".Length).Trim();
                        }
                        else if (line.StartsWith("#Description:", StringComparison.OrdinalIgnoreCase))
                        {
                            result.Description = line.Substring("#Description:".Length).Trim();
                        }
                        else if (string.Equals(line, "#Pieces", StringComparison.OrdinalIgnoreCase))
                        {
                            inPiecesSection = true;
                            inIgnoredSection = false;
                        }
                        else if (string.Equals(line, "#SnapPoints", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(line, "#SNAP", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(line, "#Terrain", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(line, "#Paint", StringComparison.OrdinalIgnoreCase))
                        {
                            inPiecesSection = false;
                            inIgnoredSection = true;
                        }

                        continue;
                    }

                    if (inIgnoredSection && !inPiecesSection)
                    {
                        continue;
                    }

                    // Accept rows once in #Pieces, or if the file omits section headers altogether.
                    if (TryParsePieceRow(line, out BlueprintPieceRow row))
                    {
                        result.Pieces.Add(row);
                    }
                }
            }

            return result;
        }

        private static bool TryParsePieceRow(string line, out BlueprintPieceRow row)
        {
            row = null;
            string[] parts = line.Split(';');
            if (parts.Length < 4)
            {
                return false;
            }

            string prefab = parts[0].Trim();
            if (string.IsNullOrEmpty(prefab))
            {
                return false;
            }

            // Detect PlanBuild format (Prefab;Category;X;Y;Z;RX;RY;RZ;RW...) vs compact (Prefab;X;Y;Z;RX;RY;RZ;RW)
            bool hasCategoryColumn = parts.Length >= 5 &&
                                     !TryParseFloat(parts[1], out float _);

            string category = hasCategoryColumn ? parts[1].Trim() : string.Empty;
            int offset = hasCategoryColumn ? 2 : 1;

            if (parts.Length < offset + 3)
            {
                return false;
            }

            if (!TryParseFloat(parts[offset], out float px) ||
                !TryParseFloat(parts[offset + 1], out float py) ||
                !TryParseFloat(parts[offset + 2], out float pz))
            {
                return false;
            }

            float rx = 0f;
            float ry = 0f;
            float rz = 0f;
            float rw = 1f;

            if (parts.Length >= offset + 7)
            {
                TryParseFloat(parts[offset + 3], out rx);
                TryParseFloat(parts[offset + 4], out ry);
                TryParseFloat(parts[offset + 5], out rz);
                if (!TryParseFloat(parts[offset + 6], out rw))
                {
                    rw = 1f;
                }
            }

            row = new BlueprintPieceRow
            {
                PrefabName = prefab,
                Category = category,
                PosX = px,
                PosY = py,
                PosZ = pz,
                RotX = rx,
                RotY = ry,
                RotZ = rz,
                RotW = rw
            };
            return true;
        }

        public static CourseSidecarData ParseSidecarJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            if (!DeathrunMiniJson.TryParse(json, out object parsed, out string _) ||
                !(parsed is Dictionary<string, object> root))
            {
                return null;
            }

            var data = new CourseSidecarData
            {
                CourseName = DeathrunMiniJson.GetString(root, "CourseName", string.Empty),
                Mode = ParseGameMode(DeathrunMiniJson.GetRaw(root, "Mode"), DeathrunGameMode.LokisGauntlet),
                RunnerSpawn = ParseVec3(DeathrunMiniJson.GetRaw(root, "RunnerSpawn")),
                LokiSpawn = ParseVec3(DeathrunMiniJson.GetRaw(root, "LokiSpawn")),
                PortalOffset = ParseVec3(DeathrunMiniJson.GetRaw(root, "PortalOffset")),
                ExtractionOffset = ParseVec3(DeathrunMiniJson.GetRaw(root, "ExtractionOffset")),
                SpectatorOffset = ParseVec3(DeathrunMiniJson.GetRaw(root, "SpectatorOffset"))
            };

            List<object> trapsArr = DeathrunMiniJson.GetList(root, "Traps");
            if (trapsArr != null)
            {
                for (int i = 0; i < trapsArr.Count; i++)
                {
                    if (!(trapsArr[i] is Dictionary<string, object> tObj))
                    {
                        continue;
                    }

                    data.Traps.Add(new TrapStationDef
                    {
                        TrapId = DeathrunMiniJson.GetString(tObj, "TrapId", string.Empty),
                        DisplayName = DeathrunMiniJson.GetString(tObj, "DisplayName", string.Empty),
                        Archetype = ParseEnum(DeathrunMiniJson.GetRaw(tObj, "Archetype"), TrapArchetype.DrawbridgeDrop),
                        LeverOffset = ParseVec3(DeathrunMiniJson.GetRaw(tObj, "LeverOffset")),
                        EffectOffset = ParseVec3(DeathrunMiniJson.GetRaw(tObj, "EffectOffset")),
                        TriggerRadius = DeathrunMiniJson.GetFloat(tObj, "TriggerRadius", 4.5f),
                        TelegraphSec = DeathrunMiniJson.GetFloat(tObj, "TelegraphSec", 0.5f),
                        ActiveDurationSec = DeathrunMiniJson.GetFloat(tObj, "ActiveDurationSec", 4.0f),
                        CooldownSec = DeathrunMiniJson.GetFloat(tObj, "CooldownSec", 12.0f),
                        SingleUsePerRound = DeathrunMiniJson.GetBool(tObj, "SingleUsePerRound", false),
                        UseSnowRoller = DeathrunMiniJson.GetBool(tObj, "UseSnowRoller", false)
                    });
                }
            }

            List<object> anchorsArr = DeathrunMiniJson.GetList(root, "GrappleAnchors");
            if (anchorsArr != null)
            {
                for (int i = 0; i < anchorsArr.Count; i++)
                {
                    if (!(anchorsArr[i] is Dictionary<string, object> aObj))
                    {
                        continue;
                    }

                    data.GrappleAnchors.Add(new GrappleAnchorDef
                    {
                        AnchorId = DeathrunMiniJson.GetString(aObj, "AnchorId", string.Empty),
                        Offset = ParseVec3(DeathrunMiniJson.GetRaw(aObj, "Offset")),
                        PullForce = DeathrunMiniJson.GetFloat(aObj, "PullForce", 18f),
                        MaxLength = DeathrunMiniJson.GetFloat(aObj, "MaxLength", 24f)
                    });
                }
            }

            List<object> iceArr = DeathrunMiniJson.GetList(root, "IceZones");
            if (iceArr != null)
            {
                for (int i = 0; i < iceArr.Count; i++)
                {
                    if (!(iceArr[i] is Dictionary<string, object> zObj))
                    {
                        continue;
                    }

                    data.IceZones.Add(new IceZoneDef
                    {
                        CenterOffset = ParseVec3(DeathrunMiniJson.GetRaw(zObj, "CenterOffset")),
                        HalfExtents = ParseVec3(DeathrunMiniJson.GetRaw(zObj, "HalfExtents"))
                    });
                }
            }

            List<object> cpArr = DeathrunMiniJson.GetList(root, "Checkpoints");
            if (cpArr != null)
            {
                for (int i = 0; i < cpArr.Count; i++)
                {
                    if (!(cpArr[i] is Dictionary<string, object> cObj))
                    {
                        continue;
                    }

                    data.Checkpoints.Add(new CheckpointDef
                    {
                        CheckpointIndex = DeathrunMiniJson.GetInt(cObj, "CheckpointIndex", i),
                        Offset = ParseVec3(DeathrunMiniJson.GetRaw(cObj, "Offset")),
                        Radius = DeathrunMiniJson.GetFloat(cObj, "Radius", 4.0f)
                    });
                }
            }

            List<object> wpArr = DeathrunMiniJson.GetList(root, "Waypoints");
            if (wpArr != null)
            {
                for (int i = 0; i < wpArr.Count; i++)
                {
                    data.Waypoints.Add(ParseVec3(wpArr[i]));
                }
            }

            List<object> siegeArr = DeathrunMiniJson.GetList(root, "SiegeSpawnPoints");
            if (siegeArr != null)
            {
                for (int i = 0; i < siegeArr.Count; i++)
                {
                    data.SiegeSpawnPoints.Add(ParseVec3(siegeArr[i]));
                }
            }

            return data;
        }

        public static bool ValidateCourse(ParsedBlueprint bp, CourseSidecarData sidecar, out List<string> errors)
        {
            errors = new List<string>();

            if (bp == null)
            {
                errors.Add("ParsedBlueprint is null.");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(bp.Name))
                {
                    errors.Add("Blueprint Name must be non-empty.");
                }

                if (bp.Pieces == null || bp.Pieces.Count < MinPieceCount)
                {
                    int actual = bp.Pieces == null ? 0 : bp.Pieces.Count;
                    errors.Add($"Blueprint '{bp.Name}' has {actual} pieces; minimum required is {MinPieceCount}.");
                }
                else
                {
                    for (int i = 0; i < bp.Pieces.Count; i++)
                    {
                        BlueprintPieceRow p = bp.Pieces[i];
                        if (p == null || string.IsNullOrWhiteSpace(p.PrefabName))
                        {
                            errors.Add($"Piece index {i} has empty PrefabName.");
                            continue;
                        }

                        if (IsPrefabDisallowed(p.PrefabName))
                        {
                            errors.Add($"Piece index {i} uses disallowed prefab '{p.PrefabName}'.");
                        }

                        var pos = new Vec3Data(p.PosX, p.PosY, p.PosZ);
                        if (!IsWithinBounds(pos))
                        {
                            errors.Add(
                                $"Piece index {i} ('{p.PrefabName}') position {pos} exceeds bounds [{MinCoordinateBound}, {MaxCoordinateBound}].");
                        }
                    }
                }
            }

            if (sidecar == null)
            {
                errors.Add("CourseSidecarData is null.");
                return false;
            }

            if (string.IsNullOrWhiteSpace(sidecar.CourseName))
            {
                errors.Add("Sidecar CourseName must be non-empty.");
            }

            if (!IsValidGameMode(sidecar.Mode))
            {
                errors.Add($"Sidecar Mode '{sidecar.Mode}' is not a valid DeathrunGameMode.");
            }

            ValidatePoint("RunnerSpawn", sidecar.RunnerSpawn, errors);
            ValidatePoint("LokiSpawn", sidecar.LokiSpawn, errors);
            ValidatePoint("PortalOffset", sidecar.PortalOffset, errors);
            ValidatePoint("ExtractionOffset", sidecar.ExtractionOffset, errors);
            ValidatePoint("SpectatorOffset", sidecar.SpectatorOffset, errors);

            if (sidecar.Traps != null)
            {
                var seenTrapIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < sidecar.Traps.Count; i++)
                {
                    TrapStationDef trap = sidecar.Traps[i];
                    if (trap == null)
                    {
                        errors.Add($"Trap index {i} is null.");
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(trap.TrapId))
                    {
                        errors.Add($"Trap index {i} has empty TrapId.");
                    }
                    else if (!seenTrapIds.Add(trap.TrapId.Trim()))
                    {
                        errors.Add($"Duplicate TrapId '{trap.TrapId}'.");
                    }

                    if (!Enum.IsDefined(typeof(TrapArchetype), trap.Archetype))
                    {
                        errors.Add($"Trap '{trap.TrapId}' has invalid Archetype '{trap.Archetype}'.");
                    }

                    ValidatePoint($"Trap[{trap.TrapId}].LeverOffset", trap.LeverOffset, errors);
                    ValidatePoint($"Trap[{trap.TrapId}].EffectOffset", trap.EffectOffset, errors);

                    if (trap.TriggerRadius <= 0f || float.IsNaN(trap.TriggerRadius))
                    {
                        errors.Add($"Trap '{trap.TrapId}' TriggerRadius must be > 0.");
                    }

                    if (trap.TelegraphSec < 0f || float.IsNaN(trap.TelegraphSec))
                    {
                        errors.Add($"Trap '{trap.TrapId}' TelegraphSec must be >= 0.");
                    }

                    if (trap.ActiveDurationSec < 0f || float.IsNaN(trap.ActiveDurationSec))
                    {
                        errors.Add($"Trap '{trap.TrapId}' ActiveDurationSec must be >= 0.");
                    }

                    if (trap.CooldownSec < 0f || float.IsNaN(trap.CooldownSec))
                    {
                        errors.Add($"Trap '{trap.TrapId}' CooldownSec must be >= 0.");
                    }
                }
            }

            if (sidecar.GrappleAnchors != null)
            {
                for (int i = 0; i < sidecar.GrappleAnchors.Count; i++)
                {
                    GrappleAnchorDef anchor = sidecar.GrappleAnchors[i];
                    if (anchor == null)
                    {
                        continue;
                    }

                    ValidatePoint($"GrappleAnchor[{i}].Offset", anchor.Offset, errors);
                    if (anchor.PullForce <= 0f || anchor.MaxLength <= 0f)
                    {
                        errors.Add($"GrappleAnchor[{i}] must have PullForce > 0 and MaxLength > 0.");
                    }
                }
            }

            if (sidecar.IceZones != null)
            {
                for (int i = 0; i < sidecar.IceZones.Count; i++)
                {
                    IceZoneDef zone = sidecar.IceZones[i];
                    if (zone == null)
                    {
                        continue;
                    }

                    ValidatePoint($"IceZone[{i}].CenterOffset", zone.CenterOffset, errors);
                    if (!zone.HalfExtents.IsFinite() ||
                        zone.HalfExtents.X <= 0f ||
                        zone.HalfExtents.Y <= 0f ||
                        zone.HalfExtents.Z <= 0f)
                    {
                        errors.Add($"IceZone[{i}] HalfExtents must be strictly positive.");
                    }
                }
            }

            if (sidecar.Checkpoints != null)
            {
                for (int i = 0; i < sidecar.Checkpoints.Count; i++)
                {
                    CheckpointDef cp = sidecar.Checkpoints[i];
                    if (cp == null)
                    {
                        continue;
                    }

                    ValidatePoint($"Checkpoint[{i}].Offset", cp.Offset, errors);
                    if (cp.Radius <= 0f || float.IsNaN(cp.Radius))
                    {
                        errors.Add($"Checkpoint[{i}] Radius must be > 0.");
                    }
                }
            }

            if (sidecar.Waypoints != null)
            {
                for (int i = 0; i < sidecar.Waypoints.Count; i++)
                {
                    ValidatePoint($"Waypoint[{i}]", sidecar.Waypoints[i], errors);
                }
            }

            if (sidecar.SiegeSpawnPoints != null)
            {
                for (int i = 0; i < sidecar.SiegeSpawnPoints.Count; i++)
                {
                    ValidatePoint($"SiegeSpawnPoint[{i}]", sidecar.SiegeSpawnPoints[i], errors);
                }
            }

            // Mode-specific integrity requirements
            if (sidecar.Mode == DeathrunGameMode.LokisGauntlet)
            {
                if (sidecar.Traps == null || sidecar.Traps.Count == 0)
                {
                    errors.Add("LokisGauntlet course must define at least 1 trap station.");
                }
            }
            else if (sidecar.Mode == DeathrunGameMode.DraugrSiege)
            {
                if (sidecar.SiegeSpawnPoints == null || sidecar.SiegeSpawnPoints.Count == 0)
                {
                    errors.Add("DraugrSiege course must define at least 1 SiegeSpawnPoint.");
                }
            }

            return errors.Count == 0;
        }

        private static void ValidatePoint(string label, Vec3Data pt, List<string> errors)
        {
            if (!IsWithinBounds(pt))
            {
                errors.Add($"{label} {pt} is outside valid bounds [{MinCoordinateBound}, {MaxCoordinateBound}].");
            }
        }

        private static bool IsWithinBounds(Vec3Data pt)
        {
            return pt.IsFinite() &&
                   pt.X >= MinCoordinateBound && pt.X <= MaxCoordinateBound &&
                   pt.Y >= MinCoordinateBound && pt.Y <= MaxCoordinateBound &&
                   pt.Z >= MinCoordinateBound && pt.Z <= MaxCoordinateBound;
        }

        private static bool TryParseFloat(string token, out float value)
        {
            return float.TryParse(
                token != null ? token.Trim() : string.Empty,
                NumberStyles.Float | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out value);
        }

        private static Vec3Data ParseVec3(object raw)
        {
            if (raw is Dictionary<string, object> obj)
            {
                return new Vec3Data(
                    DeathrunMiniJson.GetFloat(obj, "X", 0f),
                    DeathrunMiniJson.GetFloat(obj, "Y", 0f),
                    DeathrunMiniJson.GetFloat(obj, "Z", 0f));
            }

            if (raw is List<object> arr && arr.Count >= 3)
            {
                return new Vec3Data(
                    DeathrunMiniJson.ToFloat(arr[0], 0f),
                    DeathrunMiniJson.ToFloat(arr[1], 0f),
                    DeathrunMiniJson.ToFloat(arr[2], 0f));
            }

            return Vec3Data.Zero;
        }

        private static bool IsValidGameMode(DeathrunGameMode mode)
        {
            int modeVal = (int)mode;
            return Enum.IsDefined(typeof(DeathrunGameMode), mode) || (modeVal >= 0 && modeVal <= 4);
        }

        private static DeathrunGameMode ParseGameMode(object raw, DeathrunGameMode fallback)
        {
            if (raw == null)
            {
                return fallback;
            }

            if (raw is string str)
            {
                string trimmed = str.Trim();
                if (Enum.TryParse(trimmed, true, out DeathrunGameMode parsed))
                {
                    return parsed;
                }

                if (string.Equals(trimmed, "RunicSpleef", StringComparison.OrdinalIgnoreCase))
                {
                    return (DeathrunGameMode)3;
                }

                if (string.Equals(trimmed, "HotPotato", StringComparison.OrdinalIgnoreCase))
                {
                    return (DeathrunGameMode)4;
                }

                if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int num) &&
                    (Enum.IsDefined(typeof(DeathrunGameMode), num) || (num >= 0 && num <= 4)))
                {
                    return (DeathrunGameMode)num;
                }

                return fallback;
            }

            int intVal = DeathrunMiniJson.ToInt(raw, (int)fallback);
            if (Enum.IsDefined(typeof(DeathrunGameMode), intVal) || (intVal >= 0 && intVal <= 4))
            {
                return (DeathrunGameMode)intVal;
            }

            return fallback;
        }

        private static TEnum ParseEnum<TEnum>(object raw, TEnum fallback) where TEnum : struct
        {
            if (raw == null)
            {
                return fallback;
            }

            if (raw is string str)
            {
                if (Enum.TryParse(str.Trim(), true, out TEnum parsed))
                {
                    return parsed;
                }

                if (int.TryParse(str.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int num) &&
                    Enum.IsDefined(typeof(TEnum), num))
                {
                    return (TEnum)Enum.ToObject(typeof(TEnum), num);
                }

                return fallback;
            }

            int intVal = DeathrunMiniJson.ToInt(raw, Convert.ToInt32(fallback, CultureInfo.InvariantCulture));
            if (Enum.IsDefined(typeof(TEnum), intVal))
            {
                return (TEnum)Enum.ToObject(typeof(TEnum), intVal);
            }

            return fallback;
        }
    }

    /// <summary>
    /// Shared zero-dependency, pure-C# JSON parser and writer used across Core and Config.
    /// Never allocates System.Collections.Generic.Queue&lt;T&gt;.
    /// </summary>
    public static class DeathrunMiniJson
    {
        public static bool TryParse(string json, out object value, out string error)
        {
            value = null;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "JSON input is empty.";
                return false;
            }

            var parser = new Parser(json);
            if (!parser.TryParseValue(out value, out error))
            {
                return false;
            }

            parser.SkipWhitespace();
            if (!parser.IsAtEnd)
            {
                error = $"Unexpected trailing character at index {parser.Index}.";
                value = null;
                return false;
            }

            return true;
        }

        public static void WriteEscapedString(StringBuilder sb, string text)
        {
            sb.Append('"');
            if (!string.IsNullOrEmpty(text))
            {
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    switch (c)
                    {
                        case '"':
                            sb.Append("\\\"");
                            break;
                        case '\\':
                            sb.Append("\\\\");
                            break;
                        case '\b':
                            sb.Append("\\b");
                            break;
                        case '\f':
                            sb.Append("\\f");
                            break;
                        case '\n':
                            sb.Append("\\n");
                            break;
                        case '\r':
                            sb.Append("\\r");
                            break;
                        case '\t':
                            sb.Append("\\t");
                            break;
                        default:
                            if (c < 0x20)
                            {
                                sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)c);
                            }
                            else
                            {
                                sb.Append(c);
                            }
                            break;
                    }
                }
            }

            sb.Append('"');
        }

        public static object GetRaw(Dictionary<string, object> dict, string key)
        {
            if (dict == null || string.IsNullOrEmpty(key))
            {
                return null;
            }

            if (dict.TryGetValue(key, out object direct))
            {
                return direct;
            }

            foreach (KeyValuePair<string, object> kv in dict)
            {
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    return kv.Value;
                }
            }

            return null;
        }

        public static string GetString(Dictionary<string, object> dict, string key, string fallback = "")
        {
            object raw = GetRaw(dict, key);
            if (raw == null)
            {
                return fallback;
            }

            return raw as string ?? Convert.ToString(raw, CultureInfo.InvariantCulture) ?? fallback;
        }

        public static float GetFloat(Dictionary<string, object> dict, string key, float fallback)
        {
            return ToFloat(GetRaw(dict, key), fallback);
        }

        public static int GetInt(Dictionary<string, object> dict, string key, int fallback)
        {
            return ToInt(GetRaw(dict, key), fallback);
        }

        public static bool GetBool(Dictionary<string, object> dict, string key, bool fallback)
        {
            object raw = GetRaw(dict, key);
            if (raw is bool b)
            {
                return b;
            }

            if (raw is string s && bool.TryParse(s, out bool parsed))
            {
                return parsed;
            }

            return fallback;
        }

        public static Dictionary<string, object> GetObject(Dictionary<string, object> dict, string key)
        {
            return GetRaw(dict, key) as Dictionary<string, object>;
        }

        public static List<object> GetList(Dictionary<string, object> dict, string key)
        {
            return GetRaw(dict, key) as List<object>;
        }

        public static float ToFloat(object raw, float fallback)
        {
            if (raw == null)
            {
                return fallback;
            }

            if (raw is double d)
            {
                return (float)d;
            }

            if (raw is long l)
            {
                return l;
            }

            if (raw is int i)
            {
                return i;
            }

            if (raw is float f)
            {
                return f;
            }

            if (raw is string s &&
                float.TryParse(s, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out float parsed))
            {
                return parsed;
            }

            return fallback;
        }

        public static int ToInt(object raw, int fallback)
        {
            if (raw == null)
            {
                return fallback;
            }

            if (raw is long l)
            {
                return (int)l;
            }

            if (raw is int i)
            {
                return i;
            }

            if (raw is double d)
            {
                return (int)Math.Round(d);
            }

            if (raw is string s &&
                int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                return parsed;
            }

            return fallback;
        }

        private sealed class Parser
        {
            private readonly string _src;
            public int Index { get; private set; }
            public bool IsAtEnd => Index >= _src.Length;

            public Parser(string src)
            {
                _src = src;
                Index = 0;
            }

            public void SkipWhitespace()
            {
                while (Index < _src.Length && char.IsWhiteSpace(_src[Index]))
                {
                    Index++;
                }
            }

            public bool TryParseValue(out object value, out string error)
            {
                value = null;
                error = string.Empty;
                SkipWhitespace();

                if (IsAtEnd)
                {
                    error = "Unexpected end of JSON input.";
                    return false;
                }

                char c = _src[Index];
                if (c == '{')
                {
                    return TryParseObject(out value, out error);
                }

                if (c == '[')
                {
                    return TryParseArray(out value, out error);
                }

                if (c == '"')
                {
                    if (!TryParseString(out string str, out error))
                    {
                        return false;
                    }

                    value = str;
                    return true;
                }

                if (c == 't' || c == 'f')
                {
                    return TryParseBool(out value, out error);
                }

                if (c == 'n')
                {
                    return TryParseNull(out value, out error);
                }

                if (c == '-' || (c >= '0' && c <= '9'))
                {
                    return TryParseNumber(out value, out error);
                }

                error = $"Unexpected token '{c}' at index {Index}.";
                return false;
            }

            private bool TryParseObject(out object value, out string error)
            {
                value = null;
                error = string.Empty;
                Index++; // consume '{'
                var dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

                SkipWhitespace();
                if (!IsAtEnd && _src[Index] == '}')
                {
                    Index++;
                    value = dict;
                    return true;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (IsAtEnd || _src[Index] != '"')
                    {
                        error = $"Expected property name string at index {Index}.";
                        return false;
                    }

                    if (!TryParseString(out string key, out error))
                    {
                        return false;
                    }

                    SkipWhitespace();
                    if (IsAtEnd || _src[Index] != ':')
                    {
                        error = $"Expected ':' after key '{key}' at index {Index}.";
                        return false;
                    }

                    Index++; // consume ':'
                    if (!TryParseValue(out object propVal, out error))
                    {
                        return false;
                    }

                    dict[key] = propVal;
                    SkipWhitespace();
                    if (IsAtEnd)
                    {
                        error = "Unterminated JSON object.";
                        return false;
                    }

                    if (_src[Index] == '}')
                    {
                        Index++;
                        value = dict;
                        return true;
                    }

                    if (_src[Index] != ',')
                    {
                        error = $"Expected ',' or '}}' in JSON object at index {Index}.";
                        return false;
                    }

                    Index++; // consume ','
                }
            }

            private bool TryParseArray(out object value, out string error)
            {
                value = null;
                error = string.Empty;
                Index++; // consume '['
                var list = new List<object>();

                SkipWhitespace();
                if (!IsAtEnd && _src[Index] == ']')
                {
                    Index++;
                    value = list;
                    return true;
                }

                while (true)
                {
                    if (!TryParseValue(out object elem, out error))
                    {
                        return false;
                    }

                    list.Add(elem);
                    SkipWhitespace();
                    if (IsAtEnd)
                    {
                        error = "Unterminated JSON array.";
                        return false;
                    }

                    if (_src[Index] == ']')
                    {
                        Index++;
                        value = list;
                        return true;
                    }

                    if (_src[Index] != ',')
                    {
                        error = $"Expected ',' or ']' in JSON array at index {Index}.";
                        return false;
                    }

                    Index++; // consume ','
                }
            }

            private bool TryParseString(out string result, out string error)
            {
                result = string.Empty;
                error = string.Empty;
                Index++; // consume '"'
                var sb = new StringBuilder();

                while (!IsAtEnd)
                {
                    char c = _src[Index++];
                    if (c == '"')
                    {
                        result = sb.ToString();
                        return true;
                    }

                    if (c == '\\')
                    {
                        if (IsAtEnd)
                        {
                            error = "Unterminated escape sequence in string.";
                            return false;
                        }

                        char esc = _src[Index++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (Index + 4 > _src.Length)
                                {
                                    error = "Incomplete unicode escape.";
                                    return false;
                                }

                                string hex = _src.Substring(Index, 4);
                                if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                                {
                                    error = $"Invalid unicode escape '\\u{hex}'.";
                                    return false;
                                }

                                sb.Append((char)code);
                                Index += 4;
                                break;
                            default:
                                error = $"Unsupported escape '\\{esc}'.";
                                return false;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }

                error = "Unterminated JSON string.";
                return false;
            }

            private bool TryParseNumber(out object value, out string error)
            {
                value = null;
                error = string.Empty;
                int start = Index;

                if (_src[Index] == '-')
                {
                    Index++;
                }

                bool isFloat = false;
                while (!IsAtEnd && _src[Index] >= '0' && _src[Index] <= '9')
                {
                    Index++;
                }

                if (!IsAtEnd && _src[Index] == '.')
                {
                    isFloat = true;
                    Index++;
                    while (!IsAtEnd && _src[Index] >= '0' && _src[Index] <= '9')
                    {
                        Index++;
                    }
                }

                if (!IsAtEnd && (_src[Index] == 'e' || _src[Index] == 'E'))
                {
                    isFloat = true;
                    Index++;
                    if (!IsAtEnd && (_src[Index] == '+' || _src[Index] == '-'))
                    {
                        Index++;
                    }

                    while (!IsAtEnd && _src[Index] >= '0' && _src[Index] <= '9')
                    {
                        Index++;
                    }
                }

                string token = _src.Substring(start, Index - start);
                if (!isFloat && long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out long lVal))
                {
                    value = lVal;
                    return true;
                }

                if (double.TryParse(token, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out double dVal))
                {
                    value = dVal;
                    return true;
                }

                error = $"Invalid number '{token}' at index {start}.";
                return false;
            }

            private bool TryParseBool(out object value, out string error)
            {
                value = null;
                error = string.Empty;
                if (_src.Length - Index >= 4 && string.Compare(_src, Index, "true", 0, 4, StringComparison.Ordinal) == 0)
                {
                    Index += 4;
                    value = true;
                    return true;
                }

                if (_src.Length - Index >= 5 && string.Compare(_src, Index, "false", 0, 5, StringComparison.Ordinal) == 0)
                {
                    Index += 5;
                    value = false;
                    return true;
                }

                error = $"Invalid boolean literal at index {Index}.";
                return false;
            }

            private bool TryParseNull(out object value, out string error)
            {
                value = null;
                error = string.Empty;
                if (_src.Length - Index >= 4 && string.Compare(_src, Index, "null", 0, 4, StringComparison.Ordinal) == 0)
                {
                    Index += 4;
                    return true;
                }

                error = $"Invalid null literal at index {Index}.";
                return false;
            }
        }
    }
}
