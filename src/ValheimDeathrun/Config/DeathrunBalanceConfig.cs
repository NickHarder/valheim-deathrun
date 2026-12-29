using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ValheimDeathrun.Core;

namespace ValheimDeathrun.Config
{
    /// <summary>
    /// Strongly-typed Live Balance Studio schema serialized to DeathrunBalance.json
    /// and replicated over DR_BalanceSync.
    /// </summary>
    public sealed class DeathrunBalanceData
    {
        public int SchemaVersion { get; set; } = 2;

        // Gauntlet & Round Timers
        public float PrepDurationSec { get; set; } = 8f;
        public float GauntletDurationSec { get; set; } = 240f;
        public float FinaleSelectDurationSec { get; set; } = 12f;
        public float FinaleDuelDurationSec { get; set; } = 60f;
        public float RoundEndDurationSec { get; set; } = 10f;

        // Gauntlet Rules, Traps & Runner Physics
        public int CheckpointLives { get; set; } = 0;
        public int LokiRatioThreshold { get; set; } = 8;
        public float LokiCatwalkSpeedMultiplier { get; set; } = 1.45f;
        public float RunnerAirControl { get; set; } = 0.65f;
        public float RunnerStaminaCostMultiplier { get; set; } = 0.25f;
        public float TrapCooldownScale { get; set; } = 1.0f;
        public float ThorTelegraphSec { get; set; } = 1.2f;
        public float BotLokiReactionDelaySec { get; set; } = 0.28f;

        // Draugr Barricade Siege
        public float SiegeFortifyDurationSec { get; set; } = 60f;
        public float SiegeNightDurationSec { get; set; } = 180f;
        public float SiegeExtractionDurationSec { get; set; } = 25f;
        public int SiegeStartingNails { get; set; } = 200;
        public int SiegeRepairCostNails { get; set; } = 8;
        public float SiegeRepairHpAmount { get; set; } = 80f;
        public float SiegeUndeadRespawnSec { get; set; } = 5f;
        public float SiegeHordeScale { get; set; } = 1.0f;

        // Ice-Skate & Basalt Knockback Derby
        public float DerbyDurationSec { get; set; } = 90f;
        public float DerbySuddenDeathSec { get; set; } = 20f;
        public float DerbyBombFuseSec { get; set; } = 2.0f;
        public int DerbyDefaultBlastRange { get; set; } = 2;
        public int DerbyDefaultMaxBombs { get; set; } = 1;
        public float DerbyPowerupDropChance { get; set; } = 0.28f;
        public float DerbyKnockbackMultiplier { get; set; } = 2.6f;

        // Gadgets & Finale Multipliers
        public float BasaltPadLifetimeSec { get; set; } = 8.0f;
        public float DerbyBasaltPadLifetimeSec { get; set; } = 10.0f;
        public float CrowbarShoveMultiplier { get; set; } = 2.4f;

        // Track 3 & 4 Polish, Audio, Radar, AI 2.0 & Mythic Twists (SchemaVersion = 2)
        public bool EnableDynamicMusicAndIndoorAudio { get; set; } = true;
        public bool EnableTacticalMinimapRadar { get; set; } = true;
        public bool EnableSlowMoKillcam { get; set; } = true;
        public bool EnablePbGhostWisp { get; set; } = true;
        public bool EnableAsksvinLavaRodeoMutator { get; set; } = false;
        public bool EnableAsksvinSkyJoustFinale { get; set; } = true;
        public float AsksvinChargeKnockbackMultiplier { get; set; } = 2.8f;
        public bool EnableSiegeShieldGeneratorDome { get; set; } = true;
        public int SiegeShieldRefuelNailCost { get; set; } = 25;
        public float SiegeShieldRefuelAmount { get; set; } = 3.0f;
        public bool EnableSiegeWave4ForsakenHerald { get; set; } = true;
        public string SiegeWave4HeraldPrefab { get; set; } = "Eikthyr";
        public bool EnableValkyrieExtractionAndRavenCast { get; set; } = true;
        public bool EnableMistlandsDemisterGauntlet { get; set; } = false;
        public float DemisterLeaderRadiusMeters { get; set; } = 12f;
        public int SiegeEinherjarCount { get; set; } = 1;

        public DeathrunBalanceData Clone()
        {
            return new DeathrunBalanceData
            {
                SchemaVersion = SchemaVersion,
                PrepDurationSec = PrepDurationSec,
                GauntletDurationSec = GauntletDurationSec,
                FinaleSelectDurationSec = FinaleSelectDurationSec,
                FinaleDuelDurationSec = FinaleDuelDurationSec,
                RoundEndDurationSec = RoundEndDurationSec,
                CheckpointLives = CheckpointLives,
                LokiRatioThreshold = LokiRatioThreshold,
                LokiCatwalkSpeedMultiplier = LokiCatwalkSpeedMultiplier,
                RunnerAirControl = RunnerAirControl,
                RunnerStaminaCostMultiplier = RunnerStaminaCostMultiplier,
                TrapCooldownScale = TrapCooldownScale,
                ThorTelegraphSec = ThorTelegraphSec,
                BotLokiReactionDelaySec = BotLokiReactionDelaySec,
                SiegeFortifyDurationSec = SiegeFortifyDurationSec,
                SiegeNightDurationSec = SiegeNightDurationSec,
                SiegeExtractionDurationSec = SiegeExtractionDurationSec,
                SiegeStartingNails = SiegeStartingNails,
                SiegeRepairCostNails = SiegeRepairCostNails,
                SiegeRepairHpAmount = SiegeRepairHpAmount,
                SiegeUndeadRespawnSec = SiegeUndeadRespawnSec,
                SiegeHordeScale = SiegeHordeScale,
                DerbyDurationSec = DerbyDurationSec,
                DerbySuddenDeathSec = DerbySuddenDeathSec,
                DerbyBombFuseSec = DerbyBombFuseSec,
                DerbyDefaultBlastRange = DerbyDefaultBlastRange,
                DerbyDefaultMaxBombs = DerbyDefaultMaxBombs,
                DerbyPowerupDropChance = DerbyPowerupDropChance,
                DerbyKnockbackMultiplier = DerbyKnockbackMultiplier,
                BasaltPadLifetimeSec = BasaltPadLifetimeSec,
                DerbyBasaltPadLifetimeSec = DerbyBasaltPadLifetimeSec,
                CrowbarShoveMultiplier = CrowbarShoveMultiplier,
                EnableDynamicMusicAndIndoorAudio = EnableDynamicMusicAndIndoorAudio,
                EnableTacticalMinimapRadar = EnableTacticalMinimapRadar,
                EnableSlowMoKillcam = EnableSlowMoKillcam,
                EnablePbGhostWisp = EnablePbGhostWisp,
                EnableAsksvinLavaRodeoMutator = EnableAsksvinLavaRodeoMutator,
                EnableAsksvinSkyJoustFinale = EnableAsksvinSkyJoustFinale,
                AsksvinChargeKnockbackMultiplier = AsksvinChargeKnockbackMultiplier,
                EnableSiegeShieldGeneratorDome = EnableSiegeShieldGeneratorDome,
                SiegeShieldRefuelNailCost = SiegeShieldRefuelNailCost,
                SiegeShieldRefuelAmount = SiegeShieldRefuelAmount,
                EnableSiegeWave4ForsakenHerald = EnableSiegeWave4ForsakenHerald,
                SiegeWave4HeraldPrefab = SiegeWave4HeraldPrefab,
                EnableValkyrieExtractionAndRavenCast = EnableValkyrieExtractionAndRavenCast,
                EnableMistlandsDemisterGauntlet = EnableMistlandsDemisterGauntlet,
                DemisterLeaderRadiusMeters = DemisterLeaderRadiusMeters,
                SiegeEinherjarCount = SiegeEinherjarCount
            };
        }
    }

    /// <summary>
    /// Pure-C# DeathrunBalance.json manager with validation clamps, JSON serialization,
    /// debounced FileSystemWatcher hot-reload, and remote RPC sync application.
    /// </summary>
    public static class DeathrunBalanceConfig
    {
        public const string BalanceFileName = "DeathrunBalance.json";
        private const long WatcherDebounceTicks = 250L * TimeSpan.TicksPerMillisecond;

        private static readonly object SyncLock = new object();
        private static FileSystemWatcher _watcher;
        private static string _activeConfigRoot;
        private static bool _reloadPending;
        private static long _lastWatcherEventUtcTicks;
        private static long _suppressWatcherUntilUtcTicks;

        public static DeathrunBalanceData Current { get; private set; } = new DeathrunBalanceData();

        public static event Action<DeathrunBalanceData> OnBalanceChanged;

        public static string ResolveConfigRoot(string overrideRoot = null)
        {
            if (!string.IsNullOrWhiteSpace(overrideRoot))
            {
                return overrideRoot.Trim();
            }

            if (!string.IsNullOrWhiteSpace(_activeConfigRoot))
            {
                return _activeConfigRoot;
            }

#if !UNIT_TESTS
            try
            {
                string bepInExConfig = BepInEx.Paths.ConfigPath;
                if (!string.IsNullOrWhiteSpace(bepInExConfig))
                {
                    return bepInExConfig;
                }
            }
            catch
            {
                // Fallback for headless test environments where BepInEx is not initialized.
            }
#endif

            return Path.Combine(Path.GetTempPath(), "ValheimDeathrunConfig");
        }

        public static string GetModConfigDirectory(string configRoot = null)
        {
            return Path.Combine(ResolveConfigRoot(configRoot), "ValheimDeathrun");
        }

        public static string GetBalanceFilePath(string configRoot = null)
        {
            return Path.Combine(GetModConfigDirectory(configRoot), BalanceFileName);
        }

        public static DeathrunBalanceData Sanitize(DeathrunBalanceData raw)
        {
            DeathrunBalanceData src = raw != null ? raw.Clone() : new DeathrunBalanceData();
            src.SchemaVersion = Math.Max(1, src.SchemaVersion);

            src.PrepDurationSec = ClampFloat(src.PrepDurationSec, 2f, 60f, 8f);
            src.GauntletDurationSec = ClampFloat(src.GauntletDurationSec, 30f, 900f, 240f);
            src.FinaleSelectDurationSec = ClampFloat(src.FinaleSelectDurationSec, 3f, 45f, 12f);
            src.FinaleDuelDurationSec = ClampFloat(src.FinaleDuelDurationSec, 15f, 300f, 60f);
            src.RoundEndDurationSec = ClampFloat(src.RoundEndDurationSec, 3f, 45f, 10f);

            src.CheckpointLives = ClampInt(src.CheckpointLives, 0, 10);
            src.LokiRatioThreshold = ClampInt(src.LokiRatioThreshold, 2, 32);
            src.LokiCatwalkSpeedMultiplier = ClampFloat(src.LokiCatwalkSpeedMultiplier, 1.0f, 3.0f, 1.45f);
            src.RunnerAirControl = ClampFloat(src.RunnerAirControl, 0.1f, 2.0f, 0.65f);
            src.RunnerStaminaCostMultiplier = ClampFloat(src.RunnerStaminaCostMultiplier, 0.0f, 2.0f, 0.25f);
            src.TrapCooldownScale = ClampFloat(src.TrapCooldownScale, 0.25f, 4.0f, 1.0f);
            src.ThorTelegraphSec = ClampFloat(src.ThorTelegraphSec, 0.4f, 4.0f, 1.2f);
            src.BotLokiReactionDelaySec = ClampFloat(src.BotLokiReactionDelaySec, 0.05f, 2.0f, 0.28f);

            src.SiegeFortifyDurationSec = ClampFloat(src.SiegeFortifyDurationSec, 10f, 300f, 60f);
            src.SiegeNightDurationSec = ClampFloat(src.SiegeNightDurationSec, 30f, 600f, 180f);
            src.SiegeExtractionDurationSec = ClampFloat(src.SiegeExtractionDurationSec, 10f, 120f, 25f);
            src.SiegeStartingNails = ClampInt(src.SiegeStartingNails, 20, 2000);
            src.SiegeRepairCostNails = ClampInt(src.SiegeRepairCostNails, 1, 100);
            src.SiegeRepairHpAmount = ClampFloat(src.SiegeRepairHpAmount, 10f, 500f, 80f);
            src.SiegeUndeadRespawnSec = ClampFloat(src.SiegeUndeadRespawnSec, 1f, 30f, 5f);
            src.SiegeHordeScale = ClampFloat(src.SiegeHordeScale, 0.25f, 4.0f, 1.0f);

            src.DerbyDurationSec = ClampFloat(src.DerbyDurationSec, 20f, 300f, 90f);
            src.DerbySuddenDeathSec = ClampFloat(src.DerbySuddenDeathSec, 5f, src.DerbyDurationSec, 20f);
            src.DerbyBombFuseSec = ClampFloat(src.DerbyBombFuseSec, 0.5f, 6.0f, 2.0f);
            src.DerbyDefaultBlastRange = ClampInt(src.DerbyDefaultBlastRange, 1, 6);
            src.DerbyDefaultMaxBombs = ClampInt(src.DerbyDefaultMaxBombs, 1, 5);
            src.DerbyPowerupDropChance = ClampFloat(src.DerbyPowerupDropChance, 0.0f, 1.0f, 0.28f);
            src.DerbyKnockbackMultiplier = ClampFloat(src.DerbyKnockbackMultiplier, 0.5f, 8.0f, 2.6f);

            src.BasaltPadLifetimeSec = ClampFloat(src.BasaltPadLifetimeSec, 2.0f, 30.0f, 8.0f);
            src.DerbyBasaltPadLifetimeSec = ClampFloat(src.DerbyBasaltPadLifetimeSec, 2.0f, 30.0f, 10.0f);
            src.CrowbarShoveMultiplier = ClampFloat(src.CrowbarShoveMultiplier, 0.5f, 8.0f, 2.4f);

            src.AsksvinChargeKnockbackMultiplier = ClampFloat(src.AsksvinChargeKnockbackMultiplier, 0.5f, 8.0f, 2.8f);
            src.SiegeShieldRefuelNailCost = ClampInt(src.SiegeShieldRefuelNailCost, 5, 200);
            src.SiegeShieldRefuelAmount = ClampFloat(src.SiegeShieldRefuelAmount, 0.5f, 10.0f, 3.0f);
            src.SiegeWave4HeraldPrefab = NormalizeHeraldPrefab(src.SiegeWave4HeraldPrefab);
            src.DemisterLeaderRadiusMeters = ClampFloat(src.DemisterLeaderRadiusMeters, 4.0f, 30.0f, 12.0f);
            src.SiegeEinherjarCount = ClampInt(src.SiegeEinherjarCount, 0, 2);

            return src;
        }

        public static void Initialize(string configRoot = null, bool enableWatcher = true)
        {
            lock (SyncLock)
            {
                _activeConfigRoot = string.IsNullOrWhiteSpace(configRoot) ? ResolveConfigRoot(null) : configRoot.Trim();
            }

            string dir = GetModConfigDirectory(_activeConfigRoot);
            string filePath = GetBalanceFilePath(_activeConfigRoot);

            try
            {
                Directory.CreateDirectory(dir);
            }
            catch
            {
                // Ignore directory errors in restricted environments.
            }

            if (File.Exists(filePath))
            {
                if (!ReloadFromDisk(_activeConfigRoot))
                {
                    SetCurrent(new DeathrunBalanceData(), raiseEvent: true);
                }
            }
            else
            {
                SaveToDisk(new DeathrunBalanceData(), _activeConfigRoot);
            }

            if (enableWatcher)
            {
                StartWatcher(dir);
            }
        }

        public static bool SaveToDisk(DeathrunBalanceData data = null, string configRoot = null)
        {
            DeathrunBalanceData sanitized = Sanitize(data ?? Current);
            string dir = GetModConfigDirectory(configRoot);
            string filePath = GetBalanceFilePath(configRoot);

            try
            {
                Directory.CreateDirectory(dir);
                lock (SyncLock)
                {
                    _suppressWatcherUntilUtcTicks = DateTime.UtcNow.Ticks + (500L * TimeSpan.TicksPerMillisecond);
                }

                string json = SerializeToJson(sanitized);
                File.WriteAllText(filePath, json, new UTF8Encoding(false));
                SetCurrent(sanitized, raiseEvent: true);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool ReloadFromDisk(string configRoot = null)
        {
            string filePath = GetBalanceFilePath(configRoot);
            if (!File.Exists(filePath))
            {
                return false;
            }

            string json;
            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(fs, Encoding.UTF8))
                {
                    json = reader.ReadToEnd();
                }
            }
            catch
            {
                return false;
            }

            if (!TryDeserializeFromJson(json, out DeathrunBalanceData parsed, out string _))
            {
                return false;
            }

            SetCurrent(parsed, raiseEvent: true);
            return true;
        }

        public static bool ApplyRemoteJson(string json, out string error)
        {
            if (!TryDeserializeFromJson(json, out DeathrunBalanceData parsed, out error))
            {
                return false;
            }

            SetCurrent(parsed, raiseEvent: true);
            return true;
        }

        public static bool ApplyRemoteJson(string json)
        {
            return ApplyRemoteJson(json, out string _);
        }

        public static bool PollPendingReload()
        {
            bool shouldReload = false;
            string root;

            lock (SyncLock)
            {
                if (_reloadPending && (DateTime.UtcNow.Ticks - _lastWatcherEventUtcTicks) >= WatcherDebounceTicks)
                {
                    _reloadPending = false;
                    shouldReload = true;
                }

                root = _activeConfigRoot;
            }

            if (shouldReload)
            {
                return ReloadFromDisk(root);
            }

            return false;
        }

        public static void DisposeWatcher()
        {
            lock (SyncLock)
            {
                if (_watcher != null)
                {
                    _watcher.EnableRaisingEvents = false;
                    _watcher.Changed -= OnBalanceFileEvent;
                    _watcher.Created -= OnBalanceFileEvent;
                    _watcher.Renamed -= OnBalanceFileRenamed;
                    _watcher.Dispose();
                    _watcher = null;
                }

                _reloadPending = false;
            }
        }

        public static void SetCurrent(DeathrunBalanceData data, bool raiseEvent = true)
        {
            DeathrunBalanceData sanitized = Sanitize(data);
            Current = sanitized;

            if (raiseEvent)
            {
                Action<DeathrunBalanceData> handlers = OnBalanceChanged;
                handlers?.Invoke(sanitized);
            }
        }

        public static string SerializeToJson(DeathrunBalanceData data)
        {
            DeathrunBalanceData d = Sanitize(data);
            var sb = new StringBuilder(1536);
            sb.Append("{\n");
            AppendInt(sb, "SchemaVersion", d.SchemaVersion, true);
            AppendFloat(sb, "PrepDurationSec", d.PrepDurationSec, true);
            AppendFloat(sb, "GauntletDurationSec", d.GauntletDurationSec, true);
            AppendFloat(sb, "FinaleSelectDurationSec", d.FinaleSelectDurationSec, true);
            AppendFloat(sb, "FinaleDuelDurationSec", d.FinaleDuelDurationSec, true);
            AppendFloat(sb, "RoundEndDurationSec", d.RoundEndDurationSec, true);
            AppendInt(sb, "CheckpointLives", d.CheckpointLives, true);
            AppendInt(sb, "LokiRatioThreshold", d.LokiRatioThreshold, true);
            AppendFloat(sb, "LokiCatwalkSpeedMultiplier", d.LokiCatwalkSpeedMultiplier, true);
            AppendFloat(sb, "RunnerAirControl", d.RunnerAirControl, true);
            AppendFloat(sb, "RunnerStaminaCostMultiplier", d.RunnerStaminaCostMultiplier, true);
            AppendFloat(sb, "TrapCooldownScale", d.TrapCooldownScale, true);
            AppendFloat(sb, "ThorTelegraphSec", d.ThorTelegraphSec, true);
            AppendFloat(sb, "BotLokiReactionDelaySec", d.BotLokiReactionDelaySec, true);
            AppendFloat(sb, "SiegeFortifyDurationSec", d.SiegeFortifyDurationSec, true);
            AppendFloat(sb, "SiegeNightDurationSec", d.SiegeNightDurationSec, true);
            AppendFloat(sb, "SiegeExtractionDurationSec", d.SiegeExtractionDurationSec, true);
            AppendInt(sb, "SiegeStartingNails", d.SiegeStartingNails, true);
            AppendInt(sb, "SiegeRepairCostNails", d.SiegeRepairCostNails, true);
            AppendFloat(sb, "SiegeRepairHpAmount", d.SiegeRepairHpAmount, true);
            AppendFloat(sb, "SiegeUndeadRespawnSec", d.SiegeUndeadRespawnSec, true);
            AppendFloat(sb, "SiegeHordeScale", d.SiegeHordeScale, true);
            AppendFloat(sb, "DerbyDurationSec", d.DerbyDurationSec, true);
            AppendFloat(sb, "DerbySuddenDeathSec", d.DerbySuddenDeathSec, true);
            AppendFloat(sb, "DerbyBombFuseSec", d.DerbyBombFuseSec, true);
            AppendInt(sb, "DerbyDefaultBlastRange", d.DerbyDefaultBlastRange, true);
            AppendInt(sb, "DerbyDefaultMaxBombs", d.DerbyDefaultMaxBombs, true);
            AppendFloat(sb, "DerbyPowerupDropChance", d.DerbyPowerupDropChance, true);
            AppendFloat(sb, "DerbyKnockbackMultiplier", d.DerbyKnockbackMultiplier, true);
            AppendFloat(sb, "BasaltPadLifetimeSec", d.BasaltPadLifetimeSec, true);
            AppendFloat(sb, "DerbyBasaltPadLifetimeSec", d.DerbyBasaltPadLifetimeSec, true);
            AppendFloat(sb, "CrowbarShoveMultiplier", d.CrowbarShoveMultiplier, true);
            AppendBool(sb, "EnableDynamicMusicAndIndoorAudio", d.EnableDynamicMusicAndIndoorAudio, true);
            AppendBool(sb, "EnableTacticalMinimapRadar", d.EnableTacticalMinimapRadar, true);
            AppendBool(sb, "EnableSlowMoKillcam", d.EnableSlowMoKillcam, true);
            AppendBool(sb, "EnablePbGhostWisp", d.EnablePbGhostWisp, true);
            AppendBool(sb, "EnableAsksvinLavaRodeoMutator", d.EnableAsksvinLavaRodeoMutator, true);
            AppendBool(sb, "EnableAsksvinSkyJoustFinale", d.EnableAsksvinSkyJoustFinale, true);
            AppendFloat(sb, "AsksvinChargeKnockbackMultiplier", d.AsksvinChargeKnockbackMultiplier, true);
            AppendBool(sb, "EnableSiegeShieldGeneratorDome", d.EnableSiegeShieldGeneratorDome, true);
            AppendInt(sb, "SiegeShieldRefuelNailCost", d.SiegeShieldRefuelNailCost, true);
            AppendFloat(sb, "SiegeShieldRefuelAmount", d.SiegeShieldRefuelAmount, true);
            AppendBool(sb, "EnableSiegeWave4ForsakenHerald", d.EnableSiegeWave4ForsakenHerald, true);
            AppendString(sb, "SiegeWave4HeraldPrefab", d.SiegeWave4HeraldPrefab, true);
            AppendBool(sb, "EnableValkyrieExtractionAndRavenCast", d.EnableValkyrieExtractionAndRavenCast, true);
            AppendBool(sb, "EnableMistlandsDemisterGauntlet", d.EnableMistlandsDemisterGauntlet, true);
            AppendFloat(sb, "DemisterLeaderRadiusMeters", d.DemisterLeaderRadiusMeters, true);
            AppendInt(sb, "SiegeEinherjarCount", d.SiegeEinherjarCount, false);
            sb.Append("}\n");
            return sb.ToString();
        }

        public static bool TryDeserializeFromJson(string json, out DeathrunBalanceData data, out string error)
        {
            data = new DeathrunBalanceData();
            error = string.Empty;

            if (!DeathrunMiniJson.TryParse(json, out object parsed, out error))
            {
                return false;
            }

            if (!(parsed is Dictionary<string, object> dict))
            {
                error = "DeathrunBalance JSON root must be an object.";
                return false;
            }

            data = Sanitize(PopulateFromDictionary(dict));
            return true;
        }

        public static DeathrunBalanceData PopulateFromDictionary(Dictionary<string, object> dict)
        {
            var d = new DeathrunBalanceData();
            if (dict == null)
            {
                return d;
            }

            d.SchemaVersion = DeathrunMiniJson.GetInt(dict, "SchemaVersion", d.SchemaVersion);
            d.PrepDurationSec = DeathrunMiniJson.GetFloat(dict, "PrepDurationSec", d.PrepDurationSec);
            d.GauntletDurationSec = DeathrunMiniJson.GetFloat(dict, "GauntletDurationSec", d.GauntletDurationSec);
            d.FinaleSelectDurationSec = DeathrunMiniJson.GetFloat(dict, "FinaleSelectDurationSec", d.FinaleSelectDurationSec);
            d.FinaleDuelDurationSec = DeathrunMiniJson.GetFloat(dict, "FinaleDuelDurationSec", d.FinaleDuelDurationSec);
            d.RoundEndDurationSec = DeathrunMiniJson.GetFloat(dict, "RoundEndDurationSec", d.RoundEndDurationSec);

            d.CheckpointLives = DeathrunMiniJson.GetInt(dict, "CheckpointLives", d.CheckpointLives);
            d.LokiRatioThreshold = DeathrunMiniJson.GetInt(dict, "LokiRatioThreshold", d.LokiRatioThreshold);
            d.LokiCatwalkSpeedMultiplier = DeathrunMiniJson.GetFloat(dict, "LokiCatwalkSpeedMultiplier", d.LokiCatwalkSpeedMultiplier);
            d.RunnerAirControl = DeathrunMiniJson.GetFloat(dict, "RunnerAirControl", d.RunnerAirControl);
            d.RunnerStaminaCostMultiplier = DeathrunMiniJson.GetFloat(dict, "RunnerStaminaCostMultiplier", d.RunnerStaminaCostMultiplier);
            d.TrapCooldownScale = DeathrunMiniJson.GetFloat(dict, "TrapCooldownScale", d.TrapCooldownScale);
            d.ThorTelegraphSec = DeathrunMiniJson.GetFloat(dict, "ThorTelegraphSec", d.ThorTelegraphSec);
            d.BotLokiReactionDelaySec = DeathrunMiniJson.GetFloat(dict, "BotLokiReactionDelaySec", d.BotLokiReactionDelaySec);

            d.SiegeFortifyDurationSec = DeathrunMiniJson.GetFloat(dict, "SiegeFortifyDurationSec", d.SiegeFortifyDurationSec);
            d.SiegeNightDurationSec = DeathrunMiniJson.GetFloat(dict, "SiegeNightDurationSec", d.SiegeNightDurationSec);
            d.SiegeExtractionDurationSec = DeathrunMiniJson.GetFloat(dict, "SiegeExtractionDurationSec", d.SiegeExtractionDurationSec);
            d.SiegeStartingNails = DeathrunMiniJson.GetInt(dict, "SiegeStartingNails", d.SiegeStartingNails);
            d.SiegeRepairCostNails = DeathrunMiniJson.GetInt(dict, "SiegeRepairCostNails", d.SiegeRepairCostNails);
            d.SiegeRepairHpAmount = DeathrunMiniJson.GetFloat(dict, "SiegeRepairHpAmount", d.SiegeRepairHpAmount);
            d.SiegeUndeadRespawnSec = DeathrunMiniJson.GetFloat(dict, "SiegeUndeadRespawnSec", d.SiegeUndeadRespawnSec);
            d.SiegeHordeScale = DeathrunMiniJson.GetFloat(dict, "SiegeHordeScale", d.SiegeHordeScale);

            d.DerbyDurationSec = DeathrunMiniJson.GetFloat(dict, "DerbyDurationSec", d.DerbyDurationSec);
            d.DerbySuddenDeathSec = DeathrunMiniJson.GetFloat(dict, "DerbySuddenDeathSec", d.DerbySuddenDeathSec);
            d.DerbyBombFuseSec = DeathrunMiniJson.GetFloat(dict, "DerbyBombFuseSec", d.DerbyBombFuseSec);
            d.DerbyDefaultBlastRange = DeathrunMiniJson.GetInt(dict, "DerbyDefaultBlastRange", d.DerbyDefaultBlastRange);
            d.DerbyDefaultMaxBombs = DeathrunMiniJson.GetInt(dict, "DerbyDefaultMaxBombs", d.DerbyDefaultMaxBombs);
            d.DerbyPowerupDropChance = DeathrunMiniJson.GetFloat(dict, "DerbyPowerupDropChance", d.DerbyPowerupDropChance);
            d.DerbyKnockbackMultiplier = DeathrunMiniJson.GetFloat(dict, "DerbyKnockbackMultiplier", d.DerbyKnockbackMultiplier);

            d.BasaltPadLifetimeSec = DeathrunMiniJson.GetFloat(dict, "BasaltPadLifetimeSec", d.BasaltPadLifetimeSec);
            d.DerbyBasaltPadLifetimeSec = DeathrunMiniJson.GetFloat(dict, "DerbyBasaltPadLifetimeSec", d.DerbyBasaltPadLifetimeSec);
            d.CrowbarShoveMultiplier = DeathrunMiniJson.GetFloat(dict, "CrowbarShoveMultiplier", d.CrowbarShoveMultiplier);

            d.EnableDynamicMusicAndIndoorAudio = DeathrunMiniJson.GetBool(dict, "EnableDynamicMusicAndIndoorAudio", d.EnableDynamicMusicAndIndoorAudio);
            d.EnableTacticalMinimapRadar = DeathrunMiniJson.GetBool(dict, "EnableTacticalMinimapRadar", d.EnableTacticalMinimapRadar);
            d.EnableSlowMoKillcam = DeathrunMiniJson.GetBool(dict, "EnableSlowMoKillcam", d.EnableSlowMoKillcam);
            d.EnablePbGhostWisp = DeathrunMiniJson.GetBool(dict, "EnablePbGhostWisp", d.EnablePbGhostWisp);
            d.EnableAsksvinLavaRodeoMutator = DeathrunMiniJson.GetBool(dict, "EnableAsksvinLavaRodeoMutator", d.EnableAsksvinLavaRodeoMutator);
            d.EnableAsksvinSkyJoustFinale = DeathrunMiniJson.GetBool(dict, "EnableAsksvinSkyJoustFinale", d.EnableAsksvinSkyJoustFinale);
            d.AsksvinChargeKnockbackMultiplier = DeathrunMiniJson.GetFloat(dict, "AsksvinChargeKnockbackMultiplier", d.AsksvinChargeKnockbackMultiplier);
            d.EnableSiegeShieldGeneratorDome = DeathrunMiniJson.GetBool(dict, "EnableSiegeShieldGeneratorDome", d.EnableSiegeShieldGeneratorDome);
            d.SiegeShieldRefuelNailCost = DeathrunMiniJson.GetInt(dict, "SiegeShieldRefuelNailCost", d.SiegeShieldRefuelNailCost);
            d.SiegeShieldRefuelAmount = DeathrunMiniJson.GetFloat(dict, "SiegeShieldRefuelAmount", d.SiegeShieldRefuelAmount);
            d.EnableSiegeWave4ForsakenHerald = DeathrunMiniJson.GetBool(dict, "EnableSiegeWave4ForsakenHerald", d.EnableSiegeWave4ForsakenHerald);
            d.SiegeWave4HeraldPrefab = DeathrunMiniJson.GetString(dict, "SiegeWave4HeraldPrefab", d.SiegeWave4HeraldPrefab);
            d.EnableValkyrieExtractionAndRavenCast = DeathrunMiniJson.GetBool(dict, "EnableValkyrieExtractionAndRavenCast", d.EnableValkyrieExtractionAndRavenCast);
            d.EnableMistlandsDemisterGauntlet = DeathrunMiniJson.GetBool(dict, "EnableMistlandsDemisterGauntlet", d.EnableMistlandsDemisterGauntlet);
            d.DemisterLeaderRadiusMeters = DeathrunMiniJson.GetFloat(dict, "DemisterLeaderRadiusMeters", d.DemisterLeaderRadiusMeters);
            d.SiegeEinherjarCount = DeathrunMiniJson.GetInt(dict, "SiegeEinherjarCount", d.SiegeEinherjarCount);

            return d;
        }

        private static void StartWatcher(string directory)
        {
            DisposeWatcher();
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return;
            }

            try
            {
                var watcher = new FileSystemWatcher(directory, BalanceFileName)
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
                    IncludeSubdirectories = false
                };

                watcher.Changed += OnBalanceFileEvent;
                watcher.Created += OnBalanceFileEvent;
                watcher.Renamed += OnBalanceFileRenamed;
                watcher.EnableRaisingEvents = true;

                lock (SyncLock)
                {
                    _watcher = watcher;
                }
            }
            catch
            {
                // Ignore watcher failures on unsupported filesystems.
            }
        }

        private static void OnBalanceFileEvent(object sender, FileSystemEventArgs e)
        {
            MarkReloadPending();
        }

        private static void OnBalanceFileRenamed(object sender, RenamedEventArgs e)
        {
            MarkReloadPending();
        }

        private static void MarkReloadPending()
        {
            lock (SyncLock)
            {
                long now = DateTime.UtcNow.Ticks;
                if (now < _suppressWatcherUntilUtcTicks)
                {
                    return;
                }

                _lastWatcherEventUtcTicks = now;
                _reloadPending = true;
            }
        }

        private static void AppendFloat(StringBuilder sb, string name, float value, bool trailingComma)
        {
            sb.Append("  \"");
            sb.Append(name);
            sb.Append("\": ");
            sb.Append(value.ToString("0.####", CultureInfo.InvariantCulture));
            if (trailingComma)
            {
                sb.Append(',');
            }

            sb.Append('\n');
        }

        private static void AppendInt(StringBuilder sb, string name, int value, bool trailingComma)
        {
            sb.Append("  \"");
            sb.Append(name);
            sb.Append("\": ");
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
            if (trailingComma)
            {
                sb.Append(',');
            }

            sb.Append('\n');
        }

        private static void AppendBool(StringBuilder sb, string name, bool value, bool trailingComma)
        {
            sb.Append("  \"");
            sb.Append(name);
            sb.Append("\": ");
            sb.Append(value ? "true" : "false");
            if (trailingComma)
            {
                sb.Append(',');
            }

            sb.Append('\n');
        }

        private static void AppendString(StringBuilder sb, string name, string value, bool trailingComma)
        {
            sb.Append("  \"");
            sb.Append(name);
            sb.Append("\": ");
            DeathrunMiniJson.WriteEscapedString(sb, value ?? string.Empty);
            if (trailingComma)
            {
                sb.Append(',');
            }

            sb.Append('\n');
        }

        private static string NormalizeHeraldPrefab(string raw)
        {
            if (string.Equals(raw != null ? raw.Trim() : string.Empty, "Abomination", StringComparison.OrdinalIgnoreCase))
            {
                return "Abomination";
            }

            return "Eikthyr";
        }

        private static float ClampFloat(float value, float min, float max, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return fallback;
            }

            if (value < min)
            {
                return min;
            }

            if (value > max)
            {
                return max;
            }

            return value;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }

            if (value > max)
            {
                return max;
            }

            return value;
        }
    }
}
