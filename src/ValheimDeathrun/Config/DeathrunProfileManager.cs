using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Config
{
    /// <summary>
    /// Pure-C# named balance profile manager with 4 built-in presets
    /// (Default, HardcoreClassic, ChaosParty, SiegeNightmare) and JSON disk persistence under
    /// BepInEx/config/ValheimDeathrun/Profiles/&lt;name&gt;.json.
    /// </summary>
    public static class DeathrunProfileManager
    {
        public const int MaxProfileNameLength = 32;

        public const string PresetDefault = "Default";
        public const string PresetHardcoreClassic = "HardcoreClassic";
        public const string PresetChaosParty = "ChaosParty";
        public const string PresetSiegeNightmare = "SiegeNightmare";

        public static readonly string[] BuiltInPresetNames =
        {
            PresetDefault,
            PresetHardcoreClassic,
            PresetChaosParty,
            PresetSiegeNightmare
        };

        public static string SanitizeProfileName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            string trimmed = raw.Trim();
            var sb = new StringBuilder(Math.Min(trimmed.Length, MaxProfileNameLength));
            for (int i = 0; i < trimmed.Length && sb.Length < MaxProfileNameLength; i++)
            {
                char c = trimmed[i];
                if ((c >= 'a' && c <= 'z') ||
                    (c >= 'A' && c <= 'Z') ||
                    (c >= '0' && c <= '9') ||
                    c == '_' ||
                    c == '-')
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        public static string GetProfilesDirectory(string configRoot = null)
        {
            return Path.Combine(DeathrunBalanceConfig.GetModConfigDirectory(configRoot), "Profiles");
        }

        public static bool TryGetBuiltInPreset(string name, out DeathrunBalanceData preset)
        {
            preset = null;
            if (string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            string key = name.Trim();
            if (string.Equals(key, PresetDefault, StringComparison.OrdinalIgnoreCase))
            {
                preset = DeathrunBalanceConfig.Sanitize(new DeathrunBalanceData());
                return true;
            }

            if (string.Equals(key, PresetHardcoreClassic, StringComparison.OrdinalIgnoreCase))
            {
                var hardcore = new DeathrunBalanceData
                {
                    CheckpointLives = 0,
                    TrapCooldownScale = 0.75f,
                    ThorTelegraphSec = 0.9f,
                    BotLokiReactionDelaySec = 0.18f,
                    RunnerStaminaCostMultiplier = 0.4f,
                    BasaltPadLifetimeSec = 5.5f,
                    DerbyBasaltPadLifetimeSec = 6.5f
                };
                preset = DeathrunBalanceConfig.Sanitize(hardcore);
                return true;
            }

            if (string.Equals(key, PresetChaosParty, StringComparison.OrdinalIgnoreCase))
            {
                var chaos = new DeathrunBalanceData
                {
                    CheckpointLives = 3,
                    TrapCooldownScale = 0.65f,
                    LokiCatwalkSpeedMultiplier = 1.6f,
                    DerbyDefaultMaxBombs = 3,
                    DerbyDefaultBlastRange = 3,
                    DerbyPowerupDropChance = 0.45f,
                    DerbyKnockbackMultiplier = 3.9f,
                    CrowbarShoveMultiplier = 3.6f,
                    BasaltPadLifetimeSec = 10.0f,
                    DerbyBasaltPadLifetimeSec = 12.0f
                };
                preset = DeathrunBalanceConfig.Sanitize(chaos);
                return true;
            }

            if (string.Equals(key, PresetSiegeNightmare, StringComparison.OrdinalIgnoreCase))
            {
                var nightmare = new DeathrunBalanceData
                {
                    SiegeFortifyDurationSec = 45f,
                    SiegeNightDurationSec = 240f,
                    SiegeExtractionDurationSec = 20f,
                    SiegeStartingNails = 120,
                    SiegeRepairCostNails = 10,
                    SiegeRepairHpAmount = 65f,
                    SiegeUndeadRespawnSec = 3.5f,
                    SiegeHordeScale = 1.5f
                };
                preset = DeathrunBalanceConfig.Sanitize(nightmare);
                return true;
            }

            return false;
        }

        public static bool SaveProfile(
            string rawName,
            DeathrunBalanceData balance,
            out string feedback,
            string configRoot = null)
        {
            string name = SanitizeProfileName(rawName);
            if (string.IsNullOrEmpty(name))
            {
                feedback = "Invalid profile name. Use 1-32 characters from [a-zA-Z0-9_-].";
                return false;
            }

            string dir = GetProfilesDirectory(configRoot);
            string filePath = Path.Combine(dir, name + ".json");
            DeathrunBalanceData sanitized = DeathrunBalanceConfig.Sanitize(balance ?? DeathrunBalanceConfig.Current);

            try
            {
                Directory.CreateDirectory(dir);
                string json = SerializeProfileEnvelope(name, sanitized);
                File.WriteAllText(filePath, json, new UTF8Encoding(false));
                feedback = $"Saved Deathrun profile '{name}'.";
                return true;
            }
            catch (Exception ex)
            {
                feedback = $"Failed to save profile '{name}': {ex.Message}";
                return false;
            }
        }

        public static bool TryLoadProfile(
            string rawName,
            out DeathrunBalanceData balance,
            out string feedback,
            string configRoot = null)
        {
            balance = new DeathrunBalanceData();
            string name = SanitizeProfileName(rawName);
            if (string.IsNullOrEmpty(name))
            {
                feedback = "Invalid profile name. Use 1-32 characters from [a-zA-Z0-9_-].";
                return false;
            }

            string filePath = Path.Combine(GetProfilesDirectory(configRoot), name + ".json");
            if (File.Exists(filePath))
            {
                string json;
                try
                {
                    using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var reader = new StreamReader(fs, Encoding.UTF8))
                    {
                        json = reader.ReadToEnd();
                    }
                }
                catch (Exception ex)
                {
                    feedback = $"Failed to read profile '{name}': {ex.Message}";
                    return false;
                }

                if (!DeathrunMiniJson.TryParse(json, out object parsed, out string parseError) ||
                    !(parsed is Dictionary<string, object> root))
                {
                    feedback = $"Invalid JSON in profile '{name}': {parseError}";
                    return false;
                }

                Dictionary<string, object> balanceObj = DeathrunMiniJson.GetObject(root, "Balance") ?? root;
                balance = DeathrunBalanceConfig.Sanitize(DeathrunBalanceConfig.PopulateFromDictionary(balanceObj));
                feedback = $"Loaded saved profile '{name}'.";
                return true;
            }

            if (TryGetBuiltInPreset(name, out DeathrunBalanceData preset))
            {
                balance = preset;
                feedback = $"Loaded built-in preset '{name}'.";
                return true;
            }

            feedback = $"Profile '{name}' does not exist.";
            return false;
        }

        public static List<string> ListProfiles(string configRoot = null)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();

            for (int i = 0; i < BuiltInPresetNames.Length; i++)
            {
                if (seen.Add(BuiltInPresetNames[i]))
                {
                    list.Add(BuiltInPresetNames[i]);
                }
            }

            string dir = GetProfilesDirectory(configRoot);
            if (Directory.Exists(dir))
            {
                try
                {
                    string[] files = Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly);
                    for (int i = 0; i < files.Length; i++)
                    {
                        string baseName = Path.GetFileNameWithoutExtension(files[i]);
                        if (!string.IsNullOrWhiteSpace(baseName) && seen.Add(baseName))
                        {
                            list.Add(baseName);
                        }
                    }
                }
                catch
                {
                    // Ignore directory enumeration failures.
                }
            }

            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        public static DeathrunBalanceData ResetToDefault(bool persistToDisk = false, string configRoot = null)
        {
            DeathrunBalanceData defaults = DeathrunBalanceConfig.Sanitize(new DeathrunBalanceData());
            if (persistToDisk)
            {
                DeathrunBalanceConfig.SaveToDisk(defaults, configRoot);
            }
            else
            {
                DeathrunBalanceConfig.SetCurrent(defaults, raiseEvent: true);
            }

            return defaults;
        }

        private static string SerializeProfileEnvelope(string name, DeathrunBalanceData balance)
        {
            string balanceJson = DeathrunBalanceConfig.SerializeToJson(balance).TrimEnd('\r', '\n');
            string indentedBalance = IndentLines(balanceJson, "  ");

            var sb = new StringBuilder(balanceJson.Length + 256);
            sb.Append("{\n");
            sb.Append("  \"SchemaVersion\": 1,\n");
            sb.Append("  \"Name\": ");
            DeathrunMiniJson.WriteEscapedString(sb, name);
            sb.Append(",\n");
            sb.Append("  \"SavedUtc\": ");
            DeathrunMiniJson.WriteEscapedString(sb, DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            sb.Append(",\n");
            sb.Append("  \"Balance\": ");
            sb.Append(indentedBalance.TrimStart());
            sb.Append("\n}\n");
            return sb.ToString();
        }

        private static string IndentLines(string text, string indent)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            string[] lines = text.Split('\n');
            var sb = new StringBuilder(text.Length + (lines.Length * indent.Length));
            for (int i = 0; i < lines.Length; i++)
            {
                sb.Append(indent);
                sb.Append(lines[i].TrimEnd('\r'));
                if (i < lines.Length - 1)
                {
                    sb.Append('\n');
                }
            }

            return sb.ToString();
        }
    }
}
