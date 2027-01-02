using System;
using System.Collections.Generic;
using BepInEx;
using HarmonyLib;
using Jotunn.Entities;
using Jotunn.Managers;
using Jotunn.Utils;
using UnityEngine;
using ValheimDeathrun.Arena;
using ValheimDeathrun.Audio;
using ValheimDeathrun.Camera;
using ValheimDeathrun.Combat;
using ValheimDeathrun.Config;
using ValheimDeathrun.Core;
using ValheimDeathrun.Match;
using ValheimDeathrun.UI;
using ValheimDeathrun.Visuals;

namespace ValheimDeathrun
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency(Jotunn.Main.ModGuid)]
    [NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
    [SynchronizationMode(AdminOnlyStrictness.IfOnServer)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = DeathrunConstants.PluginGuid;
        public const string PluginName = DeathrunConstants.PluginName;
        public const string PluginVersion = DeathrunConstants.PluginVersion;

        public static Plugin Instance { get; private set; }

        private Harmony _harmony;
        private bool _isHeadless;

        private void Awake()
        {
            Instance = this;
            _isHeadless = GUIManager.IsHeadless();

            DeathrunConfig.Bind(Config);
            DeathrunBalanceConfig.Initialize();
            DeathrunBalanceConfig.OnBalanceChanged += HandleServerBalanceChanged;
            DeathrunStateMachine.Initialize();

            CommandManager.Instance.AddConsoleCommand(new DeathrunConsoleCommand());

            PartyHubBridge.Register(
                "Valheim Deathrun, Siege & Derby",
                PluginVersion,
                DeathrunConfig.MenuKey != null ? DeathrunConfig.MenuKey.Value.ToString() : "F8",
                new[] { "LokisGauntlet", "DraugrSiege", "KnockbackDerby", "RunicSpleef", "HotPotato" },
                () => DeathrunCourseManager.ListAvailableCourses(),
                spec => DeathrunStateMachine.StartLegFromPartyHub(spec),
                reason => DeathrunStateMachine.StopLegFromPartyHub(reason),
                () => DeathrunCrossModMutex.IsOwnedByDeathrun());

            if (!_isHeadless)
            {
                DeathrunHudOverlay.Initialize();
            }

            _harmony = Harmony.CreateAndPatchAll(typeof(Plugin).Assembly, PluginGuid);
            Jotunn.Logger.LogInfo($"{PluginName} v{PluginVersion} loaded.");
        }

        private void Update()
        {
            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                DeathrunBalanceConfig.PollPendingReload();
                DeathrunStateMachine.TickServer(Time.deltaTime);
            }

            if (ZNet.instance != null)
            {
                DeathrunStateMachine.TickClient(Time.deltaTime);
            }
        }

        private void OnGUI()
        {
            if (_isHeadless)
            {
                return;
            }

            DeathrunHudOverlay.OnGuiDraw();
            DeathrunHostMenuModal.OnGuiDraw();
            DeathrunFinaleVoteModal.OnGuiDraw();
        }

        private void OnDestroy()
        {
            PartyHubBridge.Unregister();
            DeathrunBalanceConfig.OnBalanceChanged -= HandleServerBalanceChanged;
            DeathrunBalanceConfig.DisposeWatcher();

            if (Player.m_localPlayer != null)
            {
                DeathrunMovementAndGadgets.ForceDetachAllGrapples(Player.m_localPlayer);
                DeathrunMovementAndGadgets.ForceLocalDismount(Player.m_localPlayer);
                DeathrunMovementAndGadgets.RestorePhysicsDefaults(Player.m_localPlayer);
                if (CharacterSnapshotService.HasActiveSnapshot)
                {
                    CharacterSnapshotService.RestoreAndSaveOnDisconnect(Player.m_localPlayer);
                }
            }

            DeathrunMythicTwistsController.ResetAll();
            DeathrunCourseManager.ResetArenaEnvironment();
            DeathrunStateMachine.OnShutdown();
            DeathrunCrossModMutex.ReleaseIfOwned();

            if (!_isHeadless)
            {
                DeathrunGhostController.StopAndCleanup();
                DeathrunAtmosphereController.Reset();
                DeathrunKillcamController.CancelKillcam();
                DeathrunSpectatorCameraPatches.ExitSpectator();
                DeathrunTacticalRadar.Dispose();
                DeathrunCustomModelBuilder.DisposeAll();
                DeathrunCourseManager.DisposeSharedAssets();
                TrapController.DisposeSharedAssets();
                VikingVisualCloneFactory.DisposeAll();
                DeathrunHostMenuModal.Dispose();
                DeathrunFinaleVoteModal.Dispose();
                DeathrunHudOverlay.Dispose();
            }

            _harmony?.UnpatchSelf();
            _harmony = null;

            if (Instance == this)
            {
                Instance = null;
            }
        }

        private static void HandleServerBalanceChanged(DeathrunBalanceData data)
        {
            if (ZNet.instance != null && ZNet.instance.IsServer() && data != null)
            {
                DeathrunRpcBus.BroadcastBalanceJson(DeathrunBalanceConfig.SerializeToJson(data));
            }
        }

        private sealed class DeathrunConsoleCommand : ConsoleCommand
        {
            public override string Name => "dr";
            public override string Help => "ValheimDeathrun commands: dr <start|stop|practice|freerun|capture|pb|profile|status|menu>";
            public override bool IsCheat => false;

            public override void Run(string[] args)
            {
                bool isLocalAdmin = ZNet.instance == null || ZNet.instance.IsServer();
                string reply = DeathrunStateMachine.ExecuteCommand(args, isLocalAdmin);
                if (!string.IsNullOrEmpty(reply))
                {
                    global::Console.instance?.Print(reply);
                }
            }

            public override List<string> CommandOptionList()
            {
                return new List<string>
                {
                    "start gauntlet BifrostRun",
                    "start gauntlet AshlandsForgeRun",
                    "start gauntlet DeepNorthGlacierRun",
                    "start gauntlet MistlandsSpireRun",
                    "start gauntlet SunkenCryptRun",
                    "start siege MeadhallHoldout",
                    "start siege AshlandsCharredBastion",
                    "start siege MistlandsDvergrKeep",
                    "start siege DeepNorthFrosthold",
                    "start derby GlacierDerbyGrid",
                    "start derby AshlandsMagmaDonut",
                    "start spleef GlacierDerbyGrid",
                    "start hotpotato BifrostIslandPads",
                    "practice runner",
                    "practice loki",
                    "practice siege",
                    "practice derby",
                    "freerun",
                    "capture MyCourse gauntlet",
                    "capture MyHoldout siege",
                    "pb",
                    "profile list",
                    "profile load Default",
                    "profile load HardcoreClassic",
                    "profile load ChaosParty",
                    "profile load SiegeNightmare",
                    "profile reset",
                    "status",
                    "stop",
                    "menu"
                };
            }
        }

        [HarmonyPatch]
        private static class LifecycleAndChatPatches
        {
            [HarmonyPatch(typeof(Chat), nameof(Chat.SendText), new[] { typeof(Talker.Type), typeof(string) })]
            [HarmonyPrefix]
            private static bool Chat_SendText_Prefix(Chat __instance, string text)
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    return true;
                }

                string trimmed = text.Trim();
                if (!trimmed.Equals("/dr", StringComparison.OrdinalIgnoreCase) &&
                    !trimmed.StartsWith("/dr ", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                string remainder = trimmed.Length > 3 ? trimmed.Substring(3).Trim() : string.Empty;
                string[] args = string.IsNullOrEmpty(remainder)
                    ? Array.Empty<string>()
                    : remainder.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

                bool isLocalAdmin = ZNet.instance == null || ZNet.instance.IsServer();
                string reply = DeathrunStateMachine.ExecuteCommand(args, isLocalAdmin);
                if (!string.IsNullOrEmpty(reply))
                {
                    if (__instance != null)
                    {
                        __instance.AddString(reply);
                    }
                    else
                    {
                        Jotunn.Logger.LogInfo(reply);
                    }
                }

                return false;
            }

            [HarmonyPatch(typeof(ZNet), nameof(ZNet.Start))]
            [HarmonyPostfix]
            private static void ZNet_Start_Postfix(ZNet __instance)
            {
                DeathrunStateMachine.Initialize();
                DeathrunRpcBus.RegisterRpcs();

                if (__instance != null && __instance.IsServer())
                {
                    DeathrunCourseManager.SweepOrphanedCourseZdosOnStartup();
                }

                if (Player.m_localPlayer != null)
                {
                    CharacterSnapshotService.TryRecoverCrashSnapshot(Player.m_localPlayer);
                }
            }

            [HarmonyPatch(typeof(ZNet), nameof(ZNet.Shutdown))]
            [HarmonyPrefix]
            private static void ZNet_Shutdown_Prefix(ZNet __instance)
            {
                if (Player.m_localPlayer != null)
                {
                    DeathrunMovementAndGadgets.ForceDetachAllGrapples(Player.m_localPlayer);
                    DeathrunMovementAndGadgets.ForceLocalDismount(Player.m_localPlayer);
                    DeathrunMovementAndGadgets.RestorePhysicsDefaults(Player.m_localPlayer);
                    if (CharacterSnapshotService.HasActiveSnapshot)
                    {
                        CharacterSnapshotService.RestoreAndSaveOnDisconnect(Player.m_localPlayer);
                    }
                }

                if (__instance != null && __instance.IsServer())
                {
                    DeathrunStateMachine.StopMatchServer("Server shutdown");
                }

                DeathrunMythicTwistsController.ResetAll();
                DeathrunCourseManager.ResetArenaEnvironment();
                DeathrunStateMachine.OnShutdown();
                DeathrunRpcBus.ResetRegistration();
                if (!GUIManager.IsHeadless())
                {
                    DeathrunGhostController.StopAndCleanup();
                    DeathrunAtmosphereController.Reset();
                    DeathrunKillcamController.CancelKillcam();
                    DeathrunSpectatorCameraPatches.ExitSpectator();
                    DeathrunTacticalRadar.RestoreOriginalMap();
                    VikingVisualCloneFactory.DisposeAll();
                }
                DeathrunCrossModMutex.ReleaseIfOwned();
            }
        }
    }
}
