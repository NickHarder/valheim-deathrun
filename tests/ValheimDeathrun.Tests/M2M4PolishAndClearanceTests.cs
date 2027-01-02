#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ValheimDeathrun.Core;
using Xunit;

namespace ValheimDeathrun.Tests
{
    public class M2M4PolishAndClearanceTests
    {
        private static readonly string[] GauntletCourses =
        {
            "BifrostRun",
            "AshlandsForgeRun",
            "DeepNorthGlacierRun",
            "MistlandsSpireRun",
            "SunkenCryptRun"
        };

        private static readonly string[] SiegeCourses =
        {
            "MeadhallHoldout",
            "AshlandsCharredBastion",
            "MistlandsDvergrKeep",
            "DeepNorthFrosthold"
        };

        private static readonly string[] DerbyCourses =
        {
            "GlacierDerbyGrid",
            "AshlandsMagmaDonut",
            "BifrostIslandPads",
            "DeepNorthShatterRink"
        };

        // =========================================================================
        // 1. M2: All 5 Gauntlets Monumental 2.04m Pedestal Clearance (>= 0.35m)
        // =========================================================================

        [Theory]
        [InlineData("BifrostRun", 0.60f)]
        [InlineData("AshlandsForgeRun", 0.80f)]
        [InlineData("DeepNorthGlacierRun", 0.80f)]
        [InlineData("MistlandsSpireRun", 0.80f)]
        [InlineData("SunkenCryptRun", 0.80f)]
        public void AllFiveGauntlets_MonumentalPedestals_HaveCleanEastClearance_WalkwayWidth_ZeroWestBalcony_AndUnoccludedGrapples(
            string courseName,
            float minExpectedClearanceMeters)
        {
            Assert.Equal(13.45f, DeathrunConstants.UnifiedLokiPedestalX, 3);

            string coursesDir = GetDefaultCoursesDir();
            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(coursesDir, courseName + ".blueprint"), Encoding.UTF8),
                courseName);
            CourseSidecarData? sidecar = CourseValidationEngine.ParseSidecarJson(
                File.ReadAllText(Path.Combine(coursesDir, courseName + ".traps.json"), Encoding.UTF8));
            Assert.NotNull(sidecar);

            // Unified lever X alignment across all 5 widened 6.0m Gauntlets
            Assert.NotEmpty(sidecar!.Traps);
            foreach (TrapStationDef trap in sidecar.Traps)
            {
                Assert.Equal(DeathrunConstants.UnifiedLokiPedestalX, trap.LeverOffset.X, 2);
            }

            // Pedestal +X outer plinth edge: 13.45 + 0.72 = 14.17m
            float pedestalEastEdge = DeathrunConstants.UnifiedLokiPedestalX + DeathrunConstants.LokiPedestalEastHalfWidth;
            float minEastClearance = float.MaxValue;

            foreach (BlueprintPieceRow piece in bp.Pieces)
            {
                if (piece.PosX > DeathrunConstants.UnifiedLokiPedestalX &&
                    piece.PosY >= 6.0f &&
                    piece.PosY <= 8.0f &&
                    piece.PrefabName.IndexOf("floor", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    float innerFaceX = piece.PosX - EstimateWallHalfThicknessMeters(piece.PrefabName);
                    float clearance = innerFaceX - pedestalEastEdge;
                    if (clearance < minEastClearance)
                    {
                        minEastClearance = clearance;
                    }
                }
            }

            Assert.True(
                minEastClearance >= 0.35f && minEastClearance >= minExpectedClearanceMeters,
                $"Gauntlet '{courseName}' monumental pedestal East clearance is {minEastClearance:0.00}m (expected >= {minExpectedClearanceMeters:0.00}m and >= 0.35m).");

            // Widened 6.0m bridge: pedestal west plinth edge at 13.45 - 0.72 = 12.73m leaves >= 3.40m clear sprint lane,
            // and pedestal -X lever tip at 13.45 - 1.2554 = 12.1946m leaves >= 2.95m unobstructed walkway.
            float westRailInnerFace = string.Equals(courseName, "BifrostRun", StringComparison.OrdinalIgnoreCase)
                ? 9.20f
                : 9.00f;
            float pedestalWestEdge = DeathrunConstants.UnifiedLokiPedestalX - DeathrunConstants.LokiPedestalEastHalfWidth;
            float clearSprintLane = pedestalWestEdge - westRailInnerFace;
            Assert.True(
                clearSprintLane >= 3.40f,
                $"Gauntlet '{courseName}' widened Loki sprint lane is {clearSprintLane:0.00}m (expected >= 3.40m).");

            float leverWestTip = DeathrunConstants.UnifiedLokiPedestalX - DeathrunConstants.LokiPedestalLeverWestExtent;
            float walkwayClearance = leverWestTip - westRailInnerFace;
            Assert.True(
                walkwayClearance >= 2.95f,
                $"Gauntlet '{courseName}' Loki catwalk walkway clearance to lever tip is {walkwayClearance:0.00}m (expected >= 2.95m).");

            // Zero legacy floating West Spectator Balcony clutter (X <= -10)
            Assert.DoesNotContain(bp.Pieces, p => p.PosX <= -10.0f);

            // Zero grapple lantern arch occlusion & zero floating Y=0 chasm pillars at grapple anchor Zs
            foreach (GrappleAnchorDef grapple in sidecar.GrappleAnchors)
            {
                foreach (BlueprintPieceRow piece in bp.Pieces)
                {
                    if (Math.Abs(piece.PosZ - grapple.Offset.Z) < 0.1f && Math.Abs(piece.PosX) <= 4.0f)
                    {
                        string lower = piece.PrefabName.ToLowerInvariant();
                        Assert.False(
                            lower.Contains("arch") || lower.Contains("beam") || lower.Contains("pillar") || lower.Contains("column"),
                            $"Gauntlet '{courseName}' has occluding arch or floating chasm pillar '{piece.PrefabName}' at ({piece.PosX},{piece.PosY},{piece.PosZ}) on grapple Z={grapple.Offset.Z}.");
                    }
                }
            }
        }

        // =========================================================================
        // 2. M2: All 4 Sieges Pillar-Clear Aegis Pyre (Z = 2.4f) & Clean Courtyards
        // =========================================================================

        [Theory]
        [InlineData("MeadhallHoldout", false)]
        [InlineData("AshlandsCharredBastion", true)]
        [InlineData("MistlandsDvergrKeep", true)]
        [InlineData("DeepNorthFrosthold", true)]
        public void AllFourSieges_AegisPyreAtZ24_IsClearOfAllPillars_AndZeroFreestandingGatesOrEmbeddedBraziers(
            string siegeCourse,
            bool requireZeroBlueprintEmbeddedLights)
        {
            Assert.Equal(2.4f, DeathrunConstants.SiegeAegisPyreOffsetZ, 3);

            string coursesDir = GetDefaultCoursesDir();
            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(coursesDir, siegeCourse + ".blueprint"), Encoding.UTF8),
                siegeCourse);

            // Zero freestanding doors or gates across all 4 Sieges
            Assert.DoesNotContain(bp.Pieces, p =>
                string.Equals(p.PrefabName, "darkwood_gate", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.PrefabName, "wood_gate", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.PrefabName, "wood_door", StringComparison.OrdinalIgnoreCase));

            var groundPillars = bp.Pieces
                .Where(p => p.PosY <= 4.0f && IsPillarLike(p.PrefabName))
                .ToList();
            Assert.NotEmpty(groundPillars);

            // Pyre at (0, Z=2.4f) must sit >= 1.50m clear of every courtyard/loft support pillar (no Z=4.0 impalement!)
            foreach (BlueprintPieceRow pillar in groundPillars)
            {
                float dx = pillar.PosX;
                float dz = pillar.PosZ - DeathrunConstants.SiegeAegisPyreOffsetZ;
                float distXz = (float)Math.Sqrt((dx * dx) + (dz * dz));
                Assert.True(
                    distXz >= 1.50f,
                    $"Siege '{siegeCourse}' Aegis Pyre at (0, {DeathrunConstants.SiegeAegisPyreOffsetZ}) is only {distXz:0.00}m from pillar '{pillar.PrefabName}' at ({pillar.PosX},{pillar.PosY},{pillar.PosZ}).");
            }

            if (requireZeroBlueprintEmbeddedLights)
            {
                foreach (BlueprintPieceRow piece in bp.Pieces)
                {
                    if (piece.PosY > 2.5f || !IsLightLike(piece.PrefabName))
                    {
                        continue;
                    }

                    foreach (BlueprintPieceRow pillar in groundPillars)
                    {
                        if (Math.Abs(pillar.PosY - piece.PosY) > 1.5f)
                        {
                            continue;
                        }

                        float dx = piece.PosX - pillar.PosX;
                        float dz = piece.PosZ - pillar.PosZ;
                        float distXz = (float)Math.Sqrt((dx * dx) + (dz * dz));
                        Assert.True(
                            distXz >= 1.50f,
                            $"Siege '{siegeCourse}' has pillar-embedded light '{piece.PrefabName}' at ({piece.PosX},{piece.PosY},{piece.PosZ}) within {distXz:0.00}m of pillar '{pillar.PrefabName}'.");
                    }
                }
            }
        }

        // =========================================================================
        // 3. M2: All 4 Derbys Clean South Gallery (Zero Floating Clutter)
        // =========================================================================

        [Theory]
        [InlineData("GlacierDerbyGrid")]
        [InlineData("AshlandsMagmaDonut")]
        [InlineData("BifrostIslandPads")]
        [InlineData("DeepNorthShatterRink")]
        public void AllFourDerbys_HaveCleanFlushSouthGallery_WithZeroFloatingClutter(string derbyCourse)
        {
            string coursesDir = GetDefaultCoursesDir();
            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(coursesDir, derbyCourse + ".blueprint"), Encoding.UTF8),
                derbyCourse);

            Assert.DoesNotContain(bp.Pieces, p =>
                string.Equals(p.PrefabName, "darkwood_gate", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.PrefabName, "darkwood_beam", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.PrefabName, "ashwood_beam_26", StringComparison.OrdinalIgnoreCase));

            // Zero cantilevered Z=-30 gallery overhang tiles
            Assert.DoesNotContain(bp.Pieces, p =>
                p.PrefabName.IndexOf("floor", StringComparison.OrdinalIgnoreCase) >= 0 &&
                Math.Abs(p.PosZ + 30.0f) < 0.05f &&
                Math.Abs(p.PosY - 27.5f) < 0.05f &&
                Math.Abs(p.PosX) <= 6.5f);

            // Zero floating Y=28.5 lights above the Y=27.5 gallery floor
            Assert.DoesNotContain(bp.Pieces, p =>
                IsLightLike(p.PrefabName) &&
                Math.Abs(p.PosZ + 28.0f) < 0.05f &&
                Math.Abs(p.PosY - 28.5f) < 0.05f &&
                Math.Abs(Math.Abs(p.PosX) - 4.0f) < 0.05f);

            // Flush Z=-28 spectator gallery remains intact across X=-6..6 step 2
            for (int x = -6; x <= 6; x += 2)
            {
                Assert.Contains(bp.Pieces, p =>
                    Math.Abs(p.PosX - x) < 0.01f &&
                    Math.Abs(p.PosY - 27.5f) < 0.01f &&
                    Math.Abs(p.PosZ + 28.0f) < 0.01f);
            }
        }

        // =========================================================================
        // 4. P0 Material Leak Fix + Zero Renderer.material in Update/LateUpdate
        // =========================================================================

        [Fact]
        public void CompiledMod_UsesMaterialPropertyBlockForGlacierTiles_AndZeroRendererMaterialInUpdateLoops()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            TypeDefinition? courseMgr = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCourseManager");
            Assert.NotNull(courseMgr);

            MethodDefinition? tileCore = courseMgr!.Methods.FirstOrDefault(m => m.Name == "InstantiateZeroZdoTileCore");
            Assert.NotNull(tileCore);
            Assert.True(tileCore!.HasBody);

            var tileCoreCalls = tileCore.Body.Instructions
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();

            Assert.Contains(tileCoreCalls, mr => mr.DeclaringType.Name == "Renderer" && mr.Name == "SetPropertyBlock");
            Assert.Contains(tileCoreCalls, mr => mr.DeclaringType.Name == "MaterialPropertyBlock" && mr.Name == "SetColor");
            Assert.DoesNotContain(tileCoreCalls, mr =>
                mr.DeclaringType.Name == "Renderer" &&
                (mr.Name == "get_material" || mr.Name == "get_materials" || mr.Name == "set_material" || mr.Name == "set_materials"));

            // Audit EVERY Update / LateUpdate across the entire compiled assembly for ZERO Renderer.material / .materials calls
            var updateViolations = new List<string>();
            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody ||
                        (!string.Equals(method.Name, "Update", StringComparison.Ordinal) &&
                         !string.Equals(method.Name, "LateUpdate", StringComparison.Ordinal)))
                    {
                        continue;
                    }

                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if (instr.Operand is MethodReference mr &&
                            IsRendererType(mr.DeclaringType) &&
                            (mr.Name == "get_material" || mr.Name == "get_materials" ||
                             mr.Name == "set_material" || mr.Name == "set_materials"))
                        {
                            updateViolations.Add($"{type.FullName}.{method.Name} IL_{instr.Offset:X4} -> {mr.FullName}");
                        }
                    }
                }
            }

            Assert.True(
                updateViolations.Count == 0,
                "Renderer.material/.materials is forbidden in Update/LateUpdate:\n" + string.Join("\n", updateViolations));
        }

        // =========================================================================
        // 5. P0 Hoverable $KEY_Use Localization Audit (Zero Raw "$KEY_Use")
        // =========================================================================

        [Fact]
        public void AllHoverables_WrapKeyUseThroughLocalization_NeverLeakingRawKeyUseToken()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            // Verify DeathrunConfig.LocalizeHoverText calls Localization.Localize and replaces "$KEY_Use" -> "E"
            TypeDefinition? configType = modAssembly.MainModule.GetType("ValheimDeathrun.Config.DeathrunConfig");
            Assert.NotNull(configType);

            MethodDefinition? localizeHelper = configType!.Methods.FirstOrDefault(m => m.Name == "LocalizeHoverText");
            Assert.NotNull(localizeHelper);
            Assert.True(localizeHelper!.HasBody);

            var helperCalls = localizeHelper.Body.Instructions
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();
            var helperStrings = localizeHelper.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);

            Assert.Contains(helperCalls, mr => mr.DeclaringType.Name == "Localization" && mr.Name == "Localize");
            Assert.Contains("$KEY_Use", helperStrings);
            Assert.Contains("E", helperStrings);

            int hoverableCount = 0;
            int localizedUseHoverableCount = 0;

            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                if (!type.Interfaces.Any(iface => string.Equals(iface.InterfaceType.Name, "Hoverable", StringComparison.Ordinal)))
                {
                    continue;
                }

                hoverableCount++;
                MethodDefinition? getHoverText = type.Methods.FirstOrDefault(m => m.Name == "GetHoverText" && m.Parameters.Count == 0);
                Assert.NotNull(getHoverText);
                Assert.True(getHoverText!.HasBody);

                var strings = getHoverText.Body.Instructions
                    .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                    .Select(i => (string)i.Operand)
                    .ToList();
                var calls = getHoverText.Body.Instructions
                    .Select(i => i.Operand)
                    .OfType<MethodReference>()
                    .ToList();

                bool mentionsKeyUse = strings.Any(s => s.IndexOf("$KEY_Use", StringComparison.Ordinal) >= 0);
                if (mentionsKeyUse)
                {
                    localizedUseHoverableCount++;
                    bool invokesLocalization = calls.Any(mr =>
                        (mr.DeclaringType.Name == "DeathrunConfig" && mr.Name == "LocalizeHoverText") ||
                        (mr.DeclaringType.Name == "Localization" && mr.Name == "Localize"));
                    Assert.True(
                        invokesLocalization,
                        $"Hoverable '{type.FullName}.GetHoverText()' contains \"$KEY_Use\" without calling DeathrunConfig.LocalizeHoverText / Localization.Localize!");
                }
            }

            Assert.True(hoverableCount >= 8, $"Expected >= 8 Hoverable types, found {hoverableCount}.");
            Assert.True(localizedUseHoverableCount >= 7, $"Expected >= 7 Hoverable interactables localizing $KEY_Use, found {localizedUseHoverableCount}.");
        }

        // =========================================================================
        // 6. M4: Dynamic FormatKeyCode, Spectator Key, Loki Proximity & [F8] Guide
        // =========================================================================

        [Theory]
        [InlineData(59, "Semicolon", ";")]
        [InlineData(44, "Comma", ",")]
        [InlineData(46, "Period", ".")]
        [InlineData(47, "Slash", "/")]
        [InlineData(39, "Quote", "'")]
        [InlineData(96, "BackQuote", "`")]
        [InlineData(13, "Return", "Enter")]
        [InlineData(27, "Escape", "Esc")]
        [InlineData(32, "Space", "Space")]
        [InlineData(323, "Mouse0", "LMB")]
        [InlineData(324, "Mouse1", "RMB")]
        [InlineData(304, "LeftShift", "Shift")]
        [InlineData(306, "LeftControl", "Ctrl")]
        [InlineData(308, "LeftAlt", "Alt")]
        [InlineData(49, "Alpha1", "1")]
        [InlineData(57, "Alpha9", "9")]
        [InlineData(108, "L", "L")]
        [InlineData(289, "F8", "F8")]
        public void DeathrunKeyLabelHelper_FormatsUnityKeyCodesToCleanKeycaps(
            int unityKeyCode,
            string fallbackName,
            string expectedLabel)
        {
            Assert.Equal(expectedLabel, DeathrunKeyLabelHelper.FormatUnityKeyCodeInt(unityKeyCode, fallbackName));
        }

        [Fact]
        public void DeathrunHudObjectiveHelper_RespectsDynamicCustomKeycapsAcrossAllModes()
        {
            string lokiCue = DeathrunHudObjectiveHelper.FormatRoleObjectiveCue(
                DeathrunGameMode.LokisGauntlet, DeathrunRole.Loki, actionKey: "K", secondaryKey: "'", useKey: "F");
            Assert.Contains("[F]", lokiCue, StringComparison.Ordinal);
            Assert.Contains("[K]", lokiCue, StringComparison.Ordinal);
            Assert.DoesNotContain("[L]", lokiCue, StringComparison.Ordinal);
            Assert.DoesNotContain("[E]", lokiCue, StringComparison.Ordinal);

            string specCue = DeathrunHudObjectiveHelper.FormatRoleObjectiveCue(
                DeathrunGameMode.LokisGauntlet, DeathrunRole.Spectator, actionKey: "K", secondaryKey: "'", useKey: "F");
            Assert.Contains("[']", specCue, StringComparison.Ordinal);
            Assert.DoesNotContain("[;]", specCue, StringComparison.Ordinal);

            string spleefCue = DeathrunHudObjectiveHelper.FormatRoleObjectiveCue(
                DeathrunGameMode.RunicSpleef, DeathrunRole.DerbySkater, actionKey: "K", secondaryKey: "'", useKey: "F");
            Assert.Contains("[K]", spleefCue, StringComparison.Ordinal);
            Assert.Contains("[']", spleefCue, StringComparison.Ordinal);

            string potatoCue = DeathrunHudObjectiveHelper.FormatRoleObjectiveCue(
                DeathrunGameMode.HotPotato, DeathrunRole.DerbySkater, actionKey: "K", secondaryKey: "'", useKey: "F");
            Assert.Contains("[K]", potatoCue, StringComparison.Ordinal);
            Assert.Contains("[']", potatoCue, StringComparison.Ordinal);

            string catapultCue = DeathrunHudObjectiveHelper.FormatFinaleDuelCue(
                DeathrunFinaleMode.CatapultBasketDuel, aliveCount: 2, useKey: "F");
            Assert.Contains("[F]", catapultCue, StringComparison.Ordinal);
            Assert.DoesNotContain("[E]", catapultCue, StringComparison.Ordinal);
        }

        [Fact]
        public void CompiledMod_M4SpectatorKey_LokiProximityFallback_QuickStartGuide_AndExact4KeyCodeConfigs()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            // 1. DeathrunConfig exposes FormatKeyCode and still declares EXACTLY 4 ConfigEntry<KeyCode> properties
            TypeDefinition? configType = modAssembly.MainModule.GetType("ValheimDeathrun.Config.DeathrunConfig");
            Assert.NotNull(configType);
            Assert.Contains(configType!.Methods, m => m.Name == "FormatKeyCode" && m.IsPublic && m.IsStatic);

            int keyCodeConfigCount = configType.Properties.Count(p =>
                p.PropertyType.FullName.Contains("ConfigEntry", StringComparison.Ordinal) &&
                p.PropertyType.FullName.Contains("KeyCode", StringComparison.Ordinal));
            Assert.Equal(4, keyCodeConfigCount);

            // 2. DeathrunSpectatorCameraPatches.StepSpectator uses DeathrunConfig.SecondaryKey (no hardcoded KeyCode.Semicolon to Input.GetKeyDown)
            TypeDefinition? specType = modAssembly.MainModule.GetType("ValheimDeathrun.Camera.DeathrunSpectatorCameraPatches");
            Assert.NotNull(specType);
            MethodDefinition? stepSpec = specType!.Methods.FirstOrDefault(m => m.Name == "StepSpectator");
            Assert.NotNull(stepSpec);
            var specCalls = stepSpec!.Body.Instructions
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();
            Assert.Contains(specCalls, mr => mr.DeclaringType.Name == "DeathrunConfig" && mr.Name == "get_SecondaryKey");

            // 3. DeathrunStateMachine.ExecuteLocalPrimaryAction falls back to TrapController.TryFindNearestPedestalTrap(..., 4.2f)
            TypeDefinition? smType = modAssembly.MainModule.GetType("ValheimDeathrun.Match.DeathrunStateMachine");
            Assert.NotNull(smType);
            MethodDefinition? primaryAct = smType!.Methods.FirstOrDefault(m => m.Name == "ExecuteLocalPrimaryAction");
            Assert.NotNull(primaryAct);
            var primaryCalls = primaryAct!.Body.Instructions
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();
            var primaryFloats = primaryAct.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(primaryCalls, mr => mr.DeclaringType.Name == "TrapController" && mr.Name == "TryFindNearestPedestalTrap");
            Assert.Contains(4.2f, primaryFloats);

            // 4. DeathrunHostMenuModal includes [F8] Quick-Start Guide tab covering all modes
            TypeDefinition? hostModal = modAssembly.MainModule.GetType("ValheimDeathrun.UI.DeathrunHostMenuModal");
            Assert.NotNull(hostModal);
            MethodDefinition? guideTab = hostModal!.Methods.FirstOrDefault(m => m.Name == "DrawQuickStartGuideTab");
            Assert.NotNull(guideTab);
            var guideStrings = guideTab!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToList();
            Assert.Contains(guideStrings, s => s.IndexOf("Loki's Gauntlet", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(guideStrings, s => s.IndexOf("Aegis Pyre", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(guideStrings, s => s.IndexOf("Runic Spleef", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(guideStrings, s => s.IndexOf("Hot Potato", StringComparison.OrdinalIgnoreCase) >= 0);

            // 5. DeathrunCourseManager places SiegeAegisPyre at Z=2.4f (not legacy 3.4f)
            TypeDefinition? courseMgr = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCourseManager");
            Assert.NotNull(courseMgr);
            MethodDefinition? siegeVisuals = courseMgr!.Methods.FirstOrDefault(m => m.Name == "SpawnClientSiegeDiegeticVisuals");
            Assert.NotNull(siegeVisuals);
            var siegeFloats = siegeVisuals!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(2.4f, siegeFloats);
            Assert.DoesNotContain(3.4f, siegeFloats);

            MethodDefinition? pedestalsMethod = courseMgr.Methods.FirstOrDefault(m => m.Name == "SpawnLokiTricksterPedestals");
            Assert.NotNull(pedestalsMethod);
            var pedestalFloats = pedestalsMethod!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(13.45f, pedestalFloats);
            Assert.DoesNotContain(11.68f, pedestalFloats);
            Assert.DoesNotContain(11.98f, pedestalFloats);
            Assert.Contains(0.18f, pedestalFloats);
            Assert.Contains(1.08f, pedestalFloats);
            Assert.Contains(2.10f, pedestalFloats);
            Assert.Contains(0.96f, pedestalFloats);
            Assert.DoesNotContain(-0.20f, pedestalFloats);
            Assert.DoesNotContain(1.65f, pedestalFloats);

            TypeDefinition? trapCtrl = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.TrapController");
            Assert.NotNull(trapCtrl);
            MethodDefinition? spawnLeverMethod = trapCtrl!.Methods.FirstOrDefault(m => m.Name == "SpawnLeverObject");
            Assert.NotNull(spawnLeverMethod);
            var leverFloats = spawnLeverMethod!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(0.18f, leverFloats);
            Assert.Contains(1.08f, leverFloats);
            Assert.Contains(2.10f, leverFloats);
            Assert.Contains(0.96f, leverFloats);
            Assert.DoesNotContain(-0.32f, leverFloats);
            Assert.DoesNotContain(1.65f, leverFloats);
        }

        // =========================================================================
        // 7. M1/M5: Pendulum +-24 deg Clearance, Spleef Ice Crumble Polish,
        //           Loki Lever Slot Recess, Einherjar Melee Kit & Siege Wave Sync
        // =========================================================================

        [Fact]
        public void CompiledMod_M1M5PendulumClearance_SpleefCrumblePolish_LokiSlotRecess_AndSiegeEinherjarWaveSync()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            // 1. Strip 02: PendulumAxeSwingAnimator uses MaxSwingDegrees = 24f (never 36f)
            TypeDefinition? pendulumType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.PendulumAxeSwingAnimator");
            Assert.NotNull(pendulumType);

            FieldDefinition? maxSwingField = pendulumType!.Fields.FirstOrDefault(f => f.Name == "MaxSwingDegrees");
            Assert.NotNull(maxSwingField);
            Assert.True(maxSwingField!.IsLiteral);
            Assert.Equal(24f, Convert.ToSingle(maxSwingField.Constant), 3);

            MethodDefinition? pendulumUpdate = pendulumType.Methods.FirstOrDefault(m => m.Name == "Update");
            Assert.NotNull(pendulumUpdate);
            var pendulumFloats = pendulumUpdate!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(24f, pendulumFloats);
            Assert.DoesNotContain(36f, pendulumFloats);

            // 2. Strip 03: SpleefTileCrumbleRunner uses MaterialPropertyBlock, <= 0.35 emission,
            //    7.5 deg pre-tilt, -0.14m dip, 0.09m shudder, and frosty cyan-white shatter VFX
            TypeDefinition? mgmtType = modAssembly.MainModule.GetType("ValheimDeathrun.Combat.DeathrunMovementAndGadgets");
            Assert.NotNull(mgmtType);

            TypeDefinition? spleefRunner = mgmtType!.NestedTypes.FirstOrDefault(t => t.Name == "SpleefTileCrumbleRunner");
            Assert.NotNull(spleefRunner);
            Assert.Equal(7.5f, Convert.ToSingle(spleefRunner!.Fields.First(f => f.Name == "WarningPreTiltDegrees").Constant), 3);
            Assert.Equal(-0.14f, Convert.ToSingle(spleefRunner.Fields.First(f => f.Name == "WarningInitialDipMeters").Constant), 3);
            Assert.Equal(0.09f, Convert.ToSingle(spleefRunner.Fields.First(f => f.Name == "WarningLateralShudderMeters").Constant), 3);
            Assert.Equal(0.35f, Convert.ToSingle(spleefRunner.Fields.First(f => f.Name == "MaxWarningEmissionIntensity").Constant), 3);

            MethodDefinition? spleefBegin = spleefRunner.Methods.FirstOrDefault(m => m.Name == "Begin");
            MethodDefinition? spleefUpdate = spleefRunner.Methods.FirstOrDefault(m => m.Name == "Update");
            Assert.NotNull(spleefBegin);
            Assert.NotNull(spleefUpdate);

            var spleefUpdateCalls = spleefUpdate!.Body.Instructions
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();
            Assert.Contains(spleefUpdateCalls, mr => mr.DeclaringType.Name == "MaterialPropertyBlock" && mr.Name == "SetColor");
            Assert.Contains(spleefUpdateCalls, mr => mr.DeclaringType.Name == "Renderer" && mr.Name == "SetPropertyBlock");
            Assert.DoesNotContain(spleefBegin!.Body.Instructions, i =>
                i.OpCode == OpCodes.Newobj &&
                i.Operand is MethodReference mr &&
                mr.DeclaringType.Name == "Material");

            MethodDefinition? frostShatter = mgmtType.Methods.FirstOrDefault(m => m.Name == "SpawnFrostIceShatterVfx");
            Assert.NotNull(frostShatter);
            var frostShatterCalls = frostShatter!.Body.Instructions
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();
            Assert.Contains(frostShatterCalls, mr => mr.DeclaringType.Name == "Renderer" && mr.Name == "SetPropertyBlock");
            Assert.DoesNotContain(frostShatterCalls, mr =>
                IsRendererType(mr.DeclaringType) &&
                (mr.Name == "get_material" || mr.Name == "get_materials" || mr.Name == "set_material" || mr.Name == "set_materials"));

            // 3. Shot 10: LokiPedestal dark forged-iron pivot housing + matte recessed lever slot + X = 13.45f alignment
            TypeDefinition? builderType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCustomModelBuilder");
            Assert.NotNull(builderType);
            MethodDefinition? createLoki = builderType!.Methods.FirstOrDefault(m => m.Name == "CreateLokiPedestalInstance");
            Assert.NotNull(createLoki);
            var lokiStrings = createLoki!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Deathrun_LokiPedestal_LeverSlotRecess", lokiStrings);
            Assert.Contains("Deathrun_LokiPedestal_LeverHousing", lokiStrings);

            var createLokiCalls = createLoki.Body.Instructions
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();
            Assert.Contains(createLokiCalls, mr => mr.Name == "set_reflectionProbeUsage");

            MethodDefinition? slotRecessMethod = builderType.Methods.FirstOrDefault(m => m.Name == "EnsureLokiPedestalSlotRecessAssets");
            Assert.NotNull(slotRecessMethod);
            var slotRecessStrings = slotRecessMethod!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("_SpecularHighlights", slotRecessStrings);
            Assert.Contains("_GlossyReflections", slotRecessStrings);
            Assert.Contains("_SPECULARHIGHLIGHTS_OFF", slotRecessStrings);
            Assert.Contains("_GLOSSYREFLECTIONS_OFF", slotRecessStrings);

            var slotRecessFloats = slotRecessMethod.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldc_R4 && i.Operand is float)
                .Select(i => (float)i.Operand)
                .ToList();
            Assert.Contains(0.144f, slotRecessFloats);
            Assert.Contains(0.316f, slotRecessFloats);
            Assert.Contains(0.204f, slotRecessFloats);
            Assert.Contains(0.04f, slotRecessFloats);
            Assert.Contains(0.045f, slotRecessFloats);
            Assert.Contains(0.055f, slotRecessFloats);
            Assert.Contains(0.05f, slotRecessFloats);

            MethodDefinition? housingMatMethod = builderType.Methods.FirstOrDefault(m => m.Name == "EnsureLokiPedestalHousingIronMaterial");
            Assert.NotNull(housingMatMethod);
            var housingMatStrings = housingMatMethod!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("_Color", housingMatStrings);
            Assert.Contains("_SpecularHighlights", housingMatStrings);
            Assert.Contains("_GlossyReflections", housingMatStrings);
            Assert.Contains("_EMISSION", housingMatStrings);

            // 4. Shot 12: Einherjar Hearth-Guard equips Viking melee weapon (AxeBlackMetal/SwordBlackmetal + ShieldBlackmetal)
            //    and DeathrunHudOverlay.ResolveActiveSiegeWave matches server wave (Wave 1/4..4/4)
            TypeDefinition? botCtrl = modAssembly.MainModule.GetType("ValheimDeathrun.Match.DeathrunBotController");
            Assert.NotNull(botCtrl);
            MethodDefinition? assignOutfit = botCtrl!.Methods.FirstOrDefault(m => m.Name == "AssignRoleOutfit");
            MethodDefinition? tickGuards = botCtrl.Methods.FirstOrDefault(m => m.Name == "TickEinherjarGuards");
            Assert.NotNull(assignOutfit);
            Assert.NotNull(tickGuards);

            var outfitStrings = assignOutfit!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("AxeBlackMetal", outfitStrings);
            Assert.Contains("SwordBlackmetal", outfitStrings);
            Assert.Contains("ShieldBlackmetal", outfitStrings);
            Assert.DoesNotContain("BowHuntsman", outfitStrings);

            var guardStrings = tickGuards!.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("AxeBlackMetal", guardStrings);
            Assert.Contains("SwordBlackmetal", guardStrings);
            Assert.Contains("ShieldBlackmetal", guardStrings);
            // Dynamic range-aware weapon swap: melee+shield <= 6m, BowHuntsman for > 6m volleys, Hammer while repairing
            Assert.Contains("BowHuntsman", guardStrings);
            Assert.Contains("Hammer", guardStrings);

            TypeDefinition? hudType = modAssembly.MainModule.GetType("ValheimDeathrun.UI.DeathrunHudOverlay");
            Assert.NotNull(hudType);
            MethodDefinition? resolveWave = hudType!.Methods.FirstOrDefault(m => m.Name == "ResolveActiveSiegeWave");
            Assert.NotNull(resolveWave);
            var waveCalls = resolveWave!.Body.Instructions
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();
            Assert.Contains(waveCalls, mr => mr.DeclaringType.Name == "DeathrunStateMachine" && mr.Name == "get_ActiveWaveNumber");
            Assert.Contains(waveCalls, mr => mr.DeclaringType.Name == "DeathrunBotController" && mr.Name == "get_CurrentWaveNumber");
        }

        private static float EstimateWallHalfThicknessMeters(string prefabName)
        {
            string lower = prefabName.ToLowerInvariant();
            if (lower.Contains("2x2x2"))
            {
                return 1.0f;
            }

            if (lower.Contains("wall"))
            {
                return 0.5f;
            }

            if (lower.Contains("beam"))
            {
                return 0.1f;
            }

            return 0.25f;
        }

        // =========================================================================
        // 8. Widened 6.0m Loki Bridge (X=14.0 slabs & shifted rails) + Inward-Facing Lever Yaw
        // =========================================================================

        [Theory]
        [InlineData("BifrostRun", 14.90f)]
        [InlineData("AshlandsForgeRun", 15.50f)]
        [InlineData("DeepNorthGlacierRun", 15.50f)]
        [InlineData("MistlandsSpireRun", 16.00f)]
        [InlineData("SunkenCryptRun", 15.50f)]
        public void AllFiveGauntlets_WidenedSixMeterLokiBridge_HasOuterFloorSlabs_ShiftedEastRails_AndWideSprintLane(
            string courseName,
            float minExpectedEastRailOrWallX)
        {
            Assert.Equal(13.45f, DeathrunConstants.UnifiedLokiPedestalX, 3);
            Assert.Equal(10.95f, DeathrunConstants.LokiWalkwayLaneX, 3);

            string coursesDir = GetDefaultCoursesDir();
            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(coursesDir, courseName + ".blueprint"), Encoding.UTF8),
                courseName);
            CourseSidecarData? sidecar = CourseValidationEngine.ParseSidecarJson(
                File.ReadAllText(Path.Combine(coursesDir, courseName + ".traps.json"), Encoding.UTF8));
            Assert.NotNull(sidecar);

            // 1. Widened 3rd outer catwalk floor slab row at X = 14.0, Y = 6.0 matching X = 12.0, Y = 6.0
            var x12Floors = bp.Pieces
                .Where(p => Math.Abs(p.PosX - 12.0f) < 0.05f && Math.Abs(p.PosY - 6.0f) < 0.05f)
                .ToList();
            var x14Floors = bp.Pieces
                .Where(p => Math.Abs(p.PosX - 14.0f) < 0.05f && Math.Abs(p.PosY - 6.0f) < 0.05f)
                .ToList();
            Assert.NotEmpty(x12Floors);
            Assert.Equal(x12Floors.Count, x14Floors.Count);

            // 2. Outer support pillars/columns at X = 14.0 (Y = 0, 2, 4) matching X = 12.0
            var x12Pillars = bp.Pieces
                .Where(p => Math.Abs(p.PosX - 12.0f) < 0.05f && (Math.Abs(p.PosY) < 0.05f || Math.Abs(p.PosY - 2.0f) < 0.05f || Math.Abs(p.PosY - 4.0f) < 0.05f))
                .ToList();
            var x14Pillars = bp.Pieces
                .Where(p => Math.Abs(p.PosX - 14.0f) < 0.05f && (Math.Abs(p.PosY) < 0.05f || Math.Abs(p.PosY - 2.0f) < 0.05f || Math.Abs(p.PosY - 4.0f) < 0.05f))
                .ToList();
            Assert.NotEmpty(x12Pillars);
            Assert.Equal(x12Pillars.Count, x14Pillars.Count);

            // 3. All outer east rails/walls/torches shifted outward to >= 14.9m (zero legacy 12.8..14.5m east rail obstructions)
            var eastWallsAndRails = bp.Pieces
                .Where(p => p.PosX > DeathrunConstants.UnifiedLokiPedestalX &&
                            p.PosY > 6.0f &&
                            p.PrefabName.IndexOf("floor", StringComparison.OrdinalIgnoreCase) < 0)
                .ToList();
            Assert.NotEmpty(eastWallsAndRails);
            Assert.All(eastWallsAndRails, p =>
            {
                Assert.True(
                    p.PosX >= 14.90f - 0.01f && p.PosX >= minExpectedEastRailOrWallX - 0.01f,
                    $"Gauntlet '{courseName}' outer east piece '{p.PrefabName}' at X={p.PosX:0.00} was not shifted to >= {minExpectedEastRailOrWallX:0.00}m.");
            });

            // 4. >= 3.40m unobstructed sprint highway beside UnifiedLokiPedestalX = 13.45f
            float westRailInnerFace = string.Equals(courseName, "BifrostRun", StringComparison.OrdinalIgnoreCase)
                ? 9.20f
                : 9.00f;
            float pedestalWestPlinth = DeathrunConstants.UnifiedLokiPedestalX - DeathrunConstants.LokiPedestalEastHalfWidth;
            Assert.True(
                pedestalWestPlinth - westRailInnerFace >= 3.40f,
                $"Gauntlet '{courseName}' sprint lane width {pedestalWestPlinth - westRailInnerFace:0.00}m must be >= 3.40m.");

            // 5. LokiSpawn sits cleanly in the widened walkable sprint lane (never inside a 13.45m pedestal)
            Assert.InRange(sidecar!.LokiSpawn.X, 10.50f, 11.50f);
        }

        [Theory]
        [InlineData(13.45f, 0f, 10.95f, 0f, 180f, -1f, 0f)]     // East catwalk (+X) -> faces West (-X, 180 deg)
        [InlineData(-13.45f, 0f, -10.95f, 0f, 0f, 1f, 0f)]      // West catwalk (-X) -> faces East (+X, 0 deg)
        [InlineData(0f, 10f, 0f, 0f, 90f, 0f, -1f)]             // North overlook (+Z) -> faces South (-Z, 90 deg)
        [InlineData(0f, -10f, 0f, 0f, 270f, 0f, 1f)]            // South overlook (-Z) -> faces North (+Z, 270 deg)
        [InlineData(5f, 5f, 5f, 5f, 180f, -1f, 0f)]             // Degenerate zero-delta fallback -> faces West (-X, 180 deg)
        public void DeathrunGroundedMath_ComputePedestalYawFacingWalkway_PointsLocalPlusXDirectlyTowardWalkway(
            float pedestalX,
            float pedestalZ,
            float walkwayX,
            float walkwayZ,
            float expectedYawDeg,
            float expectedDirX,
            float expectedDirZ)
        {
            float yawDeg = DeathrunGroundedMath.ComputePedestalYawFacingWalkway(
                pedestalX,
                pedestalZ,
                walkwayX,
                walkwayZ);

            Assert.Equal(expectedYawDeg, yawDeg, 2);

            // In Unity left-handed Y-up rotation, R_y(yaw) * local +X (1, 0, 0) = (cos(yaw), 0, -sin(yaw))
            double rad = yawDeg * (Math.PI / 180.0);
            float rotatedX = (float)Math.Cos(rad);
            float rotatedZ = (float)(-Math.Sin(rad));

            Assert.Equal(expectedDirX, rotatedX, 3);
            Assert.Equal(expectedDirZ, rotatedZ, 3);
        }

        private static bool IsPillarLike(string prefabName)
        {
            string lower = prefabName.ToLowerInvariant();
            return lower.Contains("pillar") || lower.Contains("pole") || lower.Contains("column");
        }

        private static bool IsLightLike(string prefabName)
        {
            string lower = prefabName.ToLowerInvariant();
            return lower.Contains("brazier") || lower.Contains("torch") || lower.Contains("lantern");
        }

        private static bool IsRendererType(TypeReference? typeRef)
        {
            if (typeRef == null)
            {
                return false;
            }

            string name = typeRef.Name;
            return name == "Renderer" ||
                   name == "MeshRenderer" ||
                   name == "SkinnedMeshRenderer" ||
                   name == "LineRenderer" ||
                   name == "TrailRenderer" ||
                   name == "ParticleSystemRenderer";
        }

        private static IEnumerable<TypeDefinition> CollectAllTypes(ModuleDefinition module)
        {
            foreach (TypeDefinition type in module.Types)
            {
                yield return type;
                foreach (TypeDefinition nested in CollectNestedTypes(type))
                {
                    yield return nested;
                }
            }
        }

        private static IEnumerable<TypeDefinition> CollectNestedTypes(TypeDefinition parent)
        {
            foreach (TypeDefinition nested in parent.NestedTypes)
            {
                yield return nested;
                foreach (TypeDefinition child in CollectNestedTypes(nested))
                {
                    yield return child;
                }
            }
        }

        private static string GetDefaultCoursesDir()
        {
            string repoRoot = HookCheckTests.FindRepoRoot();
            return Path.Combine(repoRoot, "src", "ValheimDeathrun", "Arena", "DefaultCourses");
        }
    }
}
