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
    public class GroundedAndCoastalCoursesTests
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

        [Fact]
        public void GroundedSiegePlacement_ComputesOriginClearance_SkirtDepth_AndDisablesVoidKillFloor()
        {
            float minGround = 42.0f;
            float maxGround = 45.4f;
            float originY = DeathrunGroundedMath.ComputeGroundedSiegeOriginY(maxGround);
            float skirtBottomY = DeathrunGroundedMath.ComputeSiegeSkirtBottomY(minGround);

            Assert.Equal(45.62f, originY, 2);
            Assert.Equal(39.5f, skirtBottomY, 2);

            DeathrunGroundedMath.ResolveDynamicKillFloors(
                DeathrunGameMode.DraugrSiege,
                originY,
                DeathrunPlacementKind.GroundedLand,
                out float killFloorY,
                out float derbyKillFloorY);

            Assert.Equal(-1000f, killFloorY);
            Assert.Equal(-1000f, derbyKillFloorY);

            var origin = new Vec3Data(3200f, originY, -3200f);
            List<Vec3Data> skirt = DeathrunGroundedMath.BuildSiegeFoundationSkirtPositions(origin, minGround);
            Assert.NotEmpty(skirt);
            Assert.All(skirt, p => Assert.True(p.Y < origin.Y && p.Y >= skirtBottomY - 0.05f));

            float flatBiomeScore = DeathrunGroundedMath.ScoreGroundedSiegeCandidate(true, 44.0f, 45.2f, 44.6f);
            float steepScore = DeathrunGroundedMath.ScoreGroundedSiegeCandidate(true, 36.0f, 52.0f, 44.0f);
            float underwaterScore = DeathrunGroundedMath.ScoreGroundedSiegeCandidate(true, 25.0f, 29.0f, 27.0f);
            Assert.True(flatBiomeScore > 0f);
            Assert.True(flatBiomeScore > steepScore);
            Assert.True(underwaterScore < 0f);
        }

        [Fact]
        public void CoastalFjordViaduct_AnchorsAt45m_WithSeabedPiersAndCoastalFinaleBastion()
        {
            Assert.Equal(45.0f, DeathrunGroundedMath.ViaductDeckAltitudeY);
            Assert.Equal(31.2f, DeathrunGroundedMath.ViaductKillFloorY);
            Assert.Equal(20.0f, DeathrunGroundedMath.ViaductSeabedAnchorY);

            DeathrunGroundedMath.ResolveDynamicKillFloors(
                DeathrunGameMode.LokisGauntlet,
                DeathrunGroundedMath.ViaductDeckAltitudeY,
                DeathrunPlacementKind.CoastalFjordViaduct,
                out float killY,
                out _);
            Assert.Equal(31.2f, killY, 2);

            var origin = new Vec3Data(2800f, 45.0f, -3600f);
            List<Vec3Data> piers = DeathrunGroundedMath.BuildViaductPierPositions(origin, 20.0f);
            Assert.NotEmpty(piers);

            // Verify every 16m station along Z = -48..+48 has piers reaching down to seabed (Y <= 21m)
            for (int z = -48; z <= 48; z += 16)
            {
                float worldZ = origin.Z + z;
                bool hasMainLeft = piers.Any(p => Math.Abs(p.X - (origin.X - 2f)) < 0.01f && Math.Abs(p.Z - worldZ) < 0.01f && p.Y <= 21.5f);
                bool hasMainRight = piers.Any(p => Math.Abs(p.X - (origin.X + 2f)) < 0.01f && Math.Abs(p.Z - worldZ) < 0.01f && p.Y <= 21.5f);
                Assert.True(hasMainLeft && hasMainRight, $"Missing viaduct seabed pier at Z offset {z}");
            }

            // Verify Loki parapet gallery piers exist under X = 10 & 12
            Assert.Contains(piers, p => Math.Abs(p.X - (origin.X + 10f)) < 0.01f && p.Y <= 21.5f);
            Assert.Contains(piers, p => Math.Abs(p.X - (origin.X + 12f)) < 0.01f && p.Y <= 21.5f);

            // Verify coastal Finale duel arena anchors beside viaduct at +42m X, Y = 46m with seabed piers
            Vec3Data coastalFinale = DeathrunGroundedMath.ComputeFinaleArenaCenter(origin);
            Assert.Equal(origin.X + 42f, coastalFinale.X, 2);
            Assert.Equal(46.0f, coastalFinale.Y, 2);
            Assert.Equal(origin.Z, coastalFinale.Z, 2);

            List<Vec3Data> catapultPiers = DeathrunGroundedMath.BuildFinaleSeaTowerPierPositions(
                coastalFinale,
                DeathrunFinaleMode.CatapultBasketDuel,
                20.0f);
            Assert.Contains(catapultPiers, p => p.Z < coastalFinale.Z - 10f && p.Y <= 21.5f);
            Assert.Contains(catapultPiers, p => p.Z > coastalFinale.Z + 10f && p.Y <= 21.5f);

            // Sky fallback keeps legacy +22m Y finale offset
            Vec3Data skyFinale = DeathrunGroundedMath.ComputeFinaleArenaCenter(new Vec3Data(4096f, 5600f, -4096f));
            Assert.Equal(5622f, skyFinale.Y, 2);

            // Coastal fjord scorer prefers deep water under viaduct + scenic cliffs around ring
            float goodFjord = DeathrunGroundedMath.ScoreCoastalFjordCandidate(18.0f, 12, 24, 48.0f);
            float shallowSite = DeathrunGroundedMath.ScoreCoastalFjordCandidate(28.0f, 12, 24, 48.0f);
            float openOceanNoShore = DeathrunGroundedMath.ScoreCoastalFjordCandidate(16.0f, 0, 24, 0f);
            Assert.True(goodFjord > 0f);
            Assert.True(shallowSite < 0f);
            Assert.True(openOceanNoShore < 0f);
        }

        [Fact]
        public void CoastalSeaColiseumDerby_AnchorsAt36m_PreservesDefaultSkyConstructor_AndPiersStayOutsidePlayfield()
        {
            // Default constructor must stay unchanged at Y = 5600 (5624 / 5612 / 5600)
            var skyDefaultSim = new DerbyGridSimulation();
            Assert.Equal(5624f, skyDefaultSim.GetCell(0, 5, 5).WorldY);
            Assert.Equal(5612f, skyDefaultSim.GetCell(1, 5, 5).WorldY);
            Assert.Equal(5600f, skyDefaultSim.GetCell(2, 5, 5).WorldY);

            // Grounded Coastal Sea-Coliseum passes origin.y = 36f -> Tier 2 = 36m, Tier 1 = 48m, Tier 0 = 60m
            var coastalSim = new DerbyGridSimulation(
                originX: 3100f,
                baseY: DeathrunGroundedMath.DerbyColiseumOriginY,
                originZ: -3100f);
            Assert.Equal(60f, coastalSim.GetCell(0, 5, 5).WorldY);
            Assert.Equal(48f, coastalSim.GetCell(1, 5, 5).WorldY);
            Assert.Equal(36f, coastalSim.GetCell(2, 5, 5).WorldY);

            DeathrunGroundedMath.ResolveDynamicKillFloors(
                DeathrunGameMode.KnockbackDerby,
                DeathrunGroundedMath.DerbyColiseumOriginY,
                DeathrunPlacementKind.CoastalBayColiseum,
                out _,
                out float coastalDerbyKillY);
            Assert.Equal(30.8f, coastalDerbyKillY, 2);

            var origin = new Vec3Data(3100f, DeathrunGroundedMath.DerbyColiseumOriginY, -3100f);
            List<Vec3Data> coliseumPiers = DeathrunGroundedMath.BuildDerbyColiseumPierPositions(origin, 20.0f);
            Assert.NotEmpty(coliseumPiers);
            Assert.All(coliseumPiers, p =>
            {
                float chebyshev = Math.Max(Math.Abs(p.X - origin.X), Math.Abs(p.Z - origin.Z));
                Assert.True(chebyshev >= 22.0f, $"Coliseum pier at ({p.X},{p.Y},{p.Z}) intrudes into [-22,+22] playfield.");
                Assert.True(p.Y <= origin.Y && p.Y >= 19.5f);
            });
            Assert.Contains(coliseumPiers, p => p.Y <= 21.0f);
        }

        [Fact]
        public void OpenWorldSiege_BuildsValidHoldoutSidecar_AndDisablesKillFloor()
        {
            Assert.True(DeathrunGroundedMath.IsOpenWorldSiegeCourseName("OpenWorldSiege"));
            Assert.True(DeathrunGroundedMath.IsOpenWorldSiegeCourseName("openworldsiege"));
            Assert.False(DeathrunGroundedMath.IsOpenWorldSiegeCourseName("MeadhallHoldout"));

            CourseSidecarData sidecar = DeathrunGroundedMath.BuildOpenWorldSiegeSidecar();
            Assert.Equal("OpenWorldSiege", sidecar.CourseName);
            Assert.Equal(DeathrunGameMode.DraugrSiege, sidecar.Mode);
            Assert.True(sidecar.SiegeSpawnPoints.Count >= 6);
            Assert.True(Vec3Data.Distance(sidecar.ExtractionOffset, sidecar.RunnerSpawn) >= 18.0f);

            DeathrunPlacementKind inferred = DeathrunGroundedMath.InferPlacementKindFromOrigin(
                DeathrunGameMode.DraugrSiege,
                "OpenWorldSiege",
                52.0f);
            Assert.Equal(DeathrunPlacementKind.OpenWorldHere, inferred);

            DeathrunGroundedMath.ResolveDynamicKillFloors(
                DeathrunGameMode.DraugrSiege,
                52.0f,
                inferred,
                out float killY,
                out float derbyKillY);
            Assert.Equal(-1000f, killY);
            Assert.Equal(-1000f, derbyKillY);
        }

        [Theory]
        [InlineData("BifrostRun")]
        [InlineData("AshlandsForgeRun")]
        [InlineData("DeepNorthGlacierRun")]
        [InlineData("MistlandsSpireRun")]
        [InlineData("SunkenCryptRun")]
        public void GauntletBlueprints_HaveSolidStartCourtyard_ContinuousLokiParapet_AndZeroFloatingLevers(string course)
        {
            string dir = GetDefaultCoursesDir();
            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(dir, course + ".blueprint"), Encoding.UTF8),
                course);
            CourseSidecarData? sidecar = CourseValidationEngine.ParseSidecarJson(
                File.ReadAllText(Path.Combine(dir, course + ".traps.json"), Encoding.UTF8));
            Assert.NotNull(sidecar);

            // Solid 6x6m Runner Start Courtyard (Z = -48, -46, -44; X = -2, 0, 2)
            foreach (float z in new[] { -48f, -46f, -44f })
            {
                foreach (float x in new[] { -2f, 0f, 2f })
                {
                    Assert.Contains(bp.Pieces, p =>
                        Math.Abs(p.PosX - x) < 0.01f &&
                        Math.Abs(p.PosY) < 0.01f &&
                        Math.Abs(p.PosZ - z) < 0.01f);
                }
            }

            // Continuous 2m-stepped Loki Parapet Gallery along X = 10 & 12, Y = 6, Z = -46..+42
            for (int z = -46; z <= 42; z += 2)
            {
                Assert.Contains(bp.Pieces, p => Math.Abs(p.PosX - 10f) < 0.01f && Math.Abs(p.PosY - 6f) < 0.01f && Math.Abs(p.PosZ - z) < 0.01f);
                Assert.Contains(bp.Pieces, p => Math.Abs(p.PosX - 12f) < 0.01f && Math.Abs(p.PosY - 6f) < 0.01f && Math.Abs(p.PosZ - z) < 0.01f);
            }

            // Every trap lever has solid floor directly beneath it
            foreach (TrapStationDef trap in sidecar!.Traps)
            {
                Assert.Contains(bp.Pieces, p =>
                    Math.Abs(p.PosX - trap.LeverOffset.X) <= 1.5f &&
                    Math.Abs(p.PosZ - trap.LeverOffset.Z) <= 1.5f &&
                    Math.Abs(p.PosY - 6.0f) <= 0.5f);
            }
        }

        [Theory]
        [InlineData("MeadhallHoldout")]
        [InlineData("AshlandsCharredBastion")]
        [InlineData("MistlandsDvergrKeep")]
        [InlineData("DeepNorthFrosthold")]
        public void SiegeBlueprints_HaveSealedArcherLofts_WithZeroFloorHoles(string course)
        {
            string dir = GetDefaultCoursesDir();
            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(dir, course + ".blueprint"), Encoding.UTF8),
                course);

            // Continuous 2m-stepped upstairs archer loft across X = -6..6, Z = 4, 6, 8 at Y = 4
            for (int z = 4; z <= 8; z += 2)
            {
                for (int x = -6; x <= 6; x += 2)
                {
                    Assert.Contains(bp.Pieces, p =>
                        Math.Abs(p.PosX - x) < 0.01f &&
                        Math.Abs(p.PosY - 4f) < 0.01f &&
                        Math.Abs(p.PosZ - z) < 0.01f);
                }
            }
        }

        [Theory]
        [InlineData("GlacierDerbyGrid")]
        [InlineData("AshlandsMagmaDonut")]
        [InlineData("BifrostIslandPads")]
        [InlineData("DeepNorthShatterRink")]
        public void DerbySeaColiseums_HaveContinuousWatchtowers_AndFlushSpectatorGallery(string course)
        {
            string dir = GetDefaultCoursesDir();
            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(dir, course + ".blueprint"), Encoding.UTF8),
                course);

            // All 4 corner watchtowers stacked flush at 2m intervals Y = 0..26 (zero 10m floating cubes!)
            foreach (float cx in new[] { -26f, 26f })
            {
                foreach (float cz in new[] { -26f, 26f })
                {
                    for (int y = 0; y <= 26; y += 2)
                    {
                        Assert.Contains(bp.Pieces, p =>
                            Math.Abs(p.PosX - cx) < 0.01f &&
                            Math.Abs(p.PosY - y) < 0.01f &&
                            Math.Abs(p.PosZ - cz) < 0.01f);
                    }
                }
            }

            // Flush South Spectator Gallery at Z = -28, X = -6..6 step 2, Y = 27.5
            for (int x = -6; x <= 6; x += 2)
            {
                Assert.Contains(bp.Pieces, p =>
                    Math.Abs(p.PosX - x) < 0.01f &&
                    Math.Abs(p.PosY - 27.5f) < 0.01f &&
                    Math.Abs(p.PosZ - (-28f)) < 0.01f);
            }
        }

        [Fact]
        public void CompiledMod_HasGroundedLocator_ConfigPlacementMode_AndZeroGenericQueue()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            TypeDefinition? locatorType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunGroundedLocator");
            Assert.NotNull(locatorType);

            TypeDefinition? configType = modAssembly.MainModule.GetType("ValheimDeathrun.Config.DeathrunConfig");
            Assert.NotNull(configType);
            Assert.Contains(configType!.Properties, p => p.Name == "CoursePlacementMode");

            // Confirm DeathrunRpcBus guards trailing CourseOrigin sync on HandleMatchState
            TypeDefinition? rpcBus = modAssembly.MainModule.GetType("ValheimDeathrun.Match.DeathrunRpcBus");
            Assert.NotNull(rpcBus);
            MethodDefinition? handleMatchState = rpcBus!.Methods.FirstOrDefault(m => m.Name == "HandleMatchState");
            Assert.NotNull(handleMatchState);
            bool readsFloatsForOrigin = handleMatchState!.Body.Instructions.Any(
                i => i.Operand is MethodReference mr && string.Equals(mr.Name, "ReadSingle", StringComparison.Ordinal));
            Assert.True(readsFloatsForOrigin, "DeathrunRpcBus.HandleMatchState must read trailing (originX, originY, originZ) floats.");

            // Confirm zero System.Collections.Generic.Queue<T> references in DeathrunGroundedLocator
            foreach (MethodDefinition m in locatorType!.Methods)
            {
                if (!m.HasBody) continue;
                foreach (Instruction instr in m.Body.Instructions)
                {
                    string opText = instr.Operand?.ToString() ?? string.Empty;
                    Assert.DoesNotContain("System.Collections.Generic.Queue", opText, StringComparison.Ordinal);
                }
            }
        }

        [Fact]
        public void OpenWorldRealVillage_ScoresVanillaVillages_Enforces150mWardBuffer_AndBuildsValidSidecar()
        {
            Assert.True(DeathrunGroundedMath.IsRealVillageSiegeCourseName("OpenWorldRealVillage"));
            Assert.True(DeathrunGroundedMath.IsRealVillageSiegeCourseName("openworldrealvillage"));
            Assert.True(DeathrunGroundedMath.IsOpenWorldAnySiegeCourseName("OpenWorldRealVillage"));
            Assert.True(DeathrunGroundedMath.IsOpenWorldAnySiegeCourseName("OpenWorldSiege"));
            Assert.False(DeathrunGroundedMath.IsRealVillageSiegeCourseName("OpenWorldSiege"));
            Assert.Equal(150f, DeathrunGroundedMath.RealVillagePrivateAreaBufferMeters);

            // All 9 real vanilla Valheim village/ruin locations must score positively when unwarded and above sea level
            string[] expectedLocations =
            {
                "WoodVillage1",
                "WoodFarm1",
                "DraugrVillage",
                "GoblinCamp2",
                "StoneTowerRuins03",
                "StoneTowerRuins07",
                "StoneTowerRuins08",
                "DvergrTown",
                "Mistlands_Harbor1"
            };

            foreach (string loc in expectedLocations)
            {
                Assert.True(
                    DeathrunGroundedMath.GetRealVillageLocationPriority(loc) > 0,
                    $"Expected positive village priority for '{loc}'.");

                float unwardedScore = DeathrunGroundedMath.ScoreRealVillageCandidate(
                    loc,
                    isPlaced: true,
                    groundY: 42.0f,
                    distanceFromReferenceMeters: 400f,
                    hasWardWithin150m: false);
                Assert.True(unwardedScore > 0f, $"Expected positive score for unwarded '{loc}', got {unwardedScore}.");

                // Any player PrivateArea ward within 150m must strictly reject the village
                float wardedScore = DeathrunGroundedMath.ScoreRealVillageCandidate(
                    loc,
                    isPlaced: true,
                    groundY: 42.0f,
                    distanceFromReferenceMeters: 100f,
                    hasWardWithin150m: true);
                Assert.True(wardedScore < 0f, $"Expected warded '{loc}' to be rejected, got {wardedScore}.");
            }

            // Unknown location or submerged site rejected
            Assert.True(DeathrunGroundedMath.ScoreRealVillageCandidate("Crypt2", true, 42f, 100f, false) < 0f);
            Assert.True(DeathrunGroundedMath.ScoreRealVillageCandidate("WoodVillage1", true, 25f, 100f, false) < 0f);

            // Placed villages outrank unplaced ones of the same type, and closer villages outrank distant ones
            float placedClose = DeathrunGroundedMath.ScoreRealVillageCandidate("WoodVillage1", true, 42f, 200f, false);
            float unplacedClose = DeathrunGroundedMath.ScoreRealVillageCandidate("WoodVillage1", false, 42f, 200f, false);
            float placedFar = DeathrunGroundedMath.ScoreRealVillageCandidate("WoodVillage1", true, 42f, 4000f, false);
            Assert.True(placedClose > unplacedClose);
            Assert.True(placedClose > placedFar);

            CourseSidecarData sidecar = DeathrunGroundedMath.BuildOpenWorldRealVillageSidecar();
            Assert.Equal("OpenWorldRealVillage", sidecar.CourseName);
            Assert.Equal(DeathrunGameMode.DraugrSiege, sidecar.Mode);
            Assert.True(sidecar.SiegeSpawnPoints.Count >= 6);
            Assert.Equal(
                DeathrunPlacementKind.OpenWorldHere,
                DeathrunGroundedMath.InferPlacementKindFromOrigin(DeathrunGameMode.DraugrSiege, "OpenWorldRealVillage", 48f));
        }

        [Fact]
        public void ZoneHasLocation3x3Filter_AndSiegeEntranceStairs_WorkDeterministically()
        {
            // All 9 zones clear -> accepted
            Assert.True(DeathrunGroundedMath.Is3x3ZoneGridFreeOfLocations((_, _) => false, 10, -12));

            // Center zone occupied -> rejected
            Assert.False(DeathrunGroundedMath.Is3x3ZoneGridFreeOfLocations((zx, zz) => zx == 10 && zz == -12, 10, -12));

            // Corner neighbor zone (+1, -1) occupied -> rejected
            Assert.False(DeathrunGroundedMath.Is3x3ZoneGridFreeOfLocations((zx, zz) => zx == 11 && zz == -13, 10, -12));

            // Zone 2 steps away (+2, 0) occupied -> outside 3x3 -> accepted
            Assert.True(DeathrunGroundedMath.Is3x3ZoneGridFreeOfLocations((zx, zz) => zx == 12 && zz == -12, 10, -12));

            // Exterior stone_stair entrance steps descend from elevated Siege origin to sloped terrain
            var origin = new Vec3Data(2400f, 48.0f, -2400f);
            List<(Vec3Data Pos, float YawDeg)> stairs = DeathrunGroundedMath.BuildSiegeEntranceStairPlacements(
                origin,
                (_, _) => 44.5f);
            Assert.NotEmpty(stairs);
            Assert.Contains(stairs, s => Math.Abs(s.YawDeg - 0f) < 0.01f);
            Assert.Contains(stairs, s => Math.Abs(s.YawDeg - 90f) < 0.01f);
            Assert.Contains(stairs, s => Math.Abs(s.YawDeg - 180f) < 0.01f);
            Assert.Contains(stairs, s => Math.Abs(s.YawDeg - 270f) < 0.01f);
            Assert.All(stairs, s => Assert.True(s.Pos.Y < origin.Y && s.Pos.Y >= 44.0f));
        }

        [Fact]
        public void CompiledMod_StripsMaterialVariationAndStaticPhysics_UsesSafeZdoDestroy_AndZeroGenericQueue()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            TypeDefinition? courseMgr = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCourseManager");
            Assert.NotNull(courseMgr);

            MethodDefinition? stripMethod = courseMgr!.Methods.FirstOrDefault(m => m.Name == "StripNetworkAndStructureComponents");
            Assert.NotNull(stripMethod);
            Assert.True(stripMethod!.HasBody);

            var stripOperands = stripMethod.Body.Instructions
                .Where(i => i.Operand != null)
                .Select(i => i.Operand.ToString() ?? string.Empty)
                .ToList();

            Assert.Contains(stripOperands, s => s.Contains("RandomMaterialValues", StringComparison.Ordinal));
            Assert.Contains(stripOperands, s => s.Contains("EffectArea", StringComparison.Ordinal));
            Assert.Contains(stripOperands, s => s.Contains("MaterialVariation", StringComparison.Ordinal));
            Assert.Contains(stripOperands, s => s.Contains("StaticPhysics", StringComparison.Ordinal));
            Assert.Contains(stripOperands, s => s.Contains("SmokeSpawner", StringComparison.Ordinal));
            Assert.Contains(stripOperands, s => s.Contains("ParticleMist", StringComparison.Ordinal));

            // Confirm SpawnSiegeDomeWardServer binds m_nview and writes ZDOVars.s_fuel directly (no instantiation-frame SetFuel RPC NRE)
            TypeDefinition? mythicTwists = modAssembly.MainModule.GetType("ValheimDeathrun.Combat.DeathrunMythicTwistsController");
            Assert.NotNull(mythicTwists);
            MethodDefinition? spawnWard = mythicTwists!.Methods.FirstOrDefault(m => m.Name == "SpawnSiegeDomeWardServer");
            Assert.NotNull(spawnWard);
            var spawnWardOps = spawnWard!.Body.Instructions
                .Where(i => i.Operand != null)
                .Select(i => i.Operand.ToString() ?? string.Empty)
                .ToList();
            Assert.Contains(spawnWardOps, s => s.Contains("m_nview", StringComparison.Ordinal));
            Assert.Contains(spawnWardOps, s => s.Contains("s_fuel", StringComparison.Ordinal));
            Assert.DoesNotContain(spawnWardOps, s => s.Contains("ShieldGenerator::SetFuel", StringComparison.Ordinal));

            // Confirm DestroyNetworkedZdoSafe exists and removes from ZNetScene.m_instances + calls ResetZDO
            MethodDefinition? safeDestroy = courseMgr.Methods.FirstOrDefault(
                m => m.Name == "DestroyNetworkedZdoSafe" &&
                     m.Parameters.Count == 1 &&
                     m.Parameters[0].ParameterType.Name == "ZDO");
            Assert.NotNull(safeDestroy);
            var safeDestroyOps = safeDestroy!.Body.Instructions
                .Where(i => i.Operand != null)
                .Select(i => i.Operand.ToString() ?? string.Empty)
                .ToList();
            Assert.Contains(safeDestroyOps, s => s.Contains("m_instances", StringComparison.Ordinal));
            Assert.Contains(safeDestroyOps, s => s.Contains("ResetZDO", StringComparison.Ordinal));

            // Confirm ZERO System.Collections.Generic.Queue<T> anywhere in the entire ValheimDeathrun.dll!
            foreach (TypeDefinition type in modAssembly.MainModule.Types)
            {
                AssertNoQueueRecursive(type);
            }
        }

        [Fact]
        public void DryLandSiegePortals_RejectsUnderwaterSteepAndRoofedAngles_AndReturnsWellSpacedPortals()
        {
            var center = new Vec3Data(2600f, 42.0f, -2600f);

            // 1. Uniform flat dry land -> returns 4 well-spaced cardinal portals within [24m, 36m]
            List<Vec3Data> flatPortals = DeathrunGroundedMath.SelectDryLandSiegePortals(
                center,
                radius: 30f,
                sampleGroundY: (_, _) => 42.0f,
                isRoofBlocked: (_, _, _) => false);

            Assert.Equal(4, flatPortals.Count);
            Assert.All(flatPortals, p =>
            {
                float dist = (float)Math.Sqrt(((p.X - center.X) * (p.X - center.X)) + ((p.Z - center.Z) * (p.Z - center.Z)));
                Assert.InRange(dist, 23.95f, 36.05f);
                Assert.True(p.Y >= 30.8f);
            });

            for (int i = 0; i < flatPortals.Count; i++)
            {
                double angI = Math.Atan2(flatPortals[i].Z - center.Z, flatPortals[i].X - center.X) * (180.0 / Math.PI);
                for (int j = i + 1; j < flatPortals.Count; j++)
                {
                    double angJ = Math.Atan2(flatPortals[j].Z - center.Z, flatPortals[j].X - center.X) * (180.0 / Math.PI);
                    double diff = Math.Abs(angI - angJ) % 360.0;
                    if (diff > 180.0) diff = 360.0 - diff;
                    Assert.True(diff >= 75.0, $"Expected well-spaced cardinal portals, got separation {diff:0.0} deg.");
                }
            }

            // 2. Mixed hostile terrain:
            //    - South (dz < -8): underwater (26.0m < 30.8m)
            //    - East  (dx > 12 && dz >= -8 && dz <= 12): steep cliff (+11m > 6m slope)
            //    - West  (dx < -12 && dz >= -8 && dz <= 12): roofed village hall
            //    - North arc + NW/NE diagonals: open walkable dry meadows (43.0m)
            Func<float, float, float> mixedGround = (wx, wz) =>
            {
                float dx = wx - center.X;
                float dz = wz - center.Z;
                if (dz < -8f)
                {
                    return 26.0f; // Submerged ocean / bay
                }

                if (dx > 12f && dz <= 12f)
                {
                    return 53.5f; // Steep cliff (+11.5m above center)
                }

                return 43.0f;
            };

            Func<float, float, float, bool> mixedRoof = (wx, _, wz) =>
            {
                float dx = wx - center.X;
                float dz = wz - center.Z;
                return dx < -12f && dz >= -8f && dz <= 12f;
            };

            List<Vec3Data> filteredPortals = DeathrunGroundedMath.SelectDryLandSiegePortals(
                center,
                radius: 30f,
                sampleGroundY: mixedGround,
                isRoofBlocked: mixedRoof);

            Assert.Equal(4, filteredPortals.Count);
            Assert.All(filteredPortals, p =>
            {
                float dx = p.X - center.X;
                float dz = p.Z - center.Z;
                float dist = (float)Math.Sqrt((dx * dx) + (dz * dz));
                Assert.InRange(dist, 23.95f, 36.05f);
                Assert.True(p.Y >= 30.8f, $"Portal at ({p.X},{p.Y},{p.Z}) is underwater.");
                Assert.True(Math.Abs(p.Y - center.Y) <= 6.0f, $"Portal at ({p.X},{p.Y},{p.Z}) exceeds 6m slope.");
                Assert.False(mixedRoof(p.X, p.Y, p.Z), $"Portal at ({p.X},{p.Y},{p.Z}) is roof-blocked.");
            });

            // 3. Radius clamping keeps portals strictly within [24m, 36m] even for out-of-range inputs
            List<Vec3Data> clampedSmall = DeathrunGroundedMath.SelectDryLandSiegePortals(
                center,
                radius: 8f,
                sampleGroundY: (_, _) => 42.0f);
            Assert.All(clampedSmall, p =>
            {
                float dist = (float)Math.Sqrt(((p.X - center.X) * (p.X - center.X)) + ((p.Z - center.Z) * (p.Z - center.Z)));
                Assert.InRange(dist, 23.95f, 36.05f);
            });
        }

        [Fact]
        public void CompiledMod_HasDryLandSiegePortalSolver_ZeroQueue_AndStripsAllDiegeticVisualComponents()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            // 1. Verify DeathrunGroundedLocator.ResolveDryLandSiegeApproachPortals exists
            TypeDefinition? locatorType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunGroundedLocator");
            Assert.NotNull(locatorType);
            MethodDefinition? solverWrapper = locatorType!.Methods.FirstOrDefault(m => m.Name == "ResolveDryLandSiegeApproachPortals");
            Assert.NotNull(solverWrapper);

            // 2. Verify DeathrunCourseManager and DeathrunBotController wire ResolveDryLandSiegeApproachPortals
            TypeDefinition? courseMgr = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCourseManager");
            Assert.NotNull(courseMgr);
            bool courseMgrCallsSolver = courseMgr!.Methods
                .Where(m => m.HasBody)
                .SelectMany(m => m.Body.Instructions)
                .Any(i => i.Operand is MethodReference mr && string.Equals(mr.Name, "ResolveDryLandSiegeApproachPortals", StringComparison.Ordinal));
            Assert.True(courseMgrCallsSolver, "DeathrunCourseManager must call ResolveDryLandSiegeApproachPortals.");

            TypeDefinition? botCtrl = modAssembly.MainModule.GetType("ValheimDeathrun.Match.DeathrunBotController");
            Assert.NotNull(botCtrl);
            bool botCtrlCallsSolver = botCtrl!.Methods
                .Where(m => m.HasBody)
                .SelectMany(m => m.Body.Instructions)
                .Any(i => i.Operand is MethodReference mr && string.Equals(mr.Name, "ResolveDryLandSiegeApproachPortals", StringComparison.Ordinal));
            Assert.True(botCtrlCallsSolver, "DeathrunBotController must wire ResolveDryLandSiegeApproachPortals.");

            // 3. Verify StripDiegeticVisualComponents strips ALL 11 mandatory components
            MethodDefinition? stripDiegetic = courseMgr.Methods.FirstOrDefault(m => m.Name == "StripDiegeticVisualComponents");
            Assert.NotNull(stripDiegetic);
            Assert.True(stripDiegetic!.HasBody);

            var diegeticStripOps = stripDiegetic.Body.Instructions
                .Where(i => i.Operand != null)
                .Select(i => i.Operand.ToString() ?? string.Empty)
                .ToList();

            string[] requiredStripped =
            {
                "EffectArea",
                "RandomMaterialValues",
                "MaterialVariation",
                "StaticPhysics",
                "Fireplace",
                "SmokeSpawner",
                "Piece",
                "WearNTear",
                "ZNetView",
                "Collider",
                "Rigidbody"
            };
            foreach (string comp in requiredStripped)
            {
                Assert.Contains(diegeticStripOps, s => s.Contains(comp, StringComparison.Ordinal));
            }

            // 4. Verify SpawnZeroZdoDiegeticVisualCore uses inactive _stagingHolder + ZNetView.m_forceDisableInit + StripDiegeticVisualComponents
            MethodDefinition? spawnDiegetic = courseMgr.Methods.FirstOrDefault(m => m.Name == "SpawnZeroZdoDiegeticVisualCore");
            Assert.NotNull(spawnDiegetic);
            Assert.True(spawnDiegetic!.HasBody);
            var spawnOps = spawnDiegetic.Body.Instructions
                .Where(i => i.Operand != null)
                .Select(i => i.Operand.ToString() ?? string.Empty)
                .ToList();
            Assert.Contains(spawnOps, s => s.Contains("EnsureStagingHolder", StringComparison.Ordinal));
            Assert.Contains(spawnOps, s => s.Contains("m_forceDisableInit", StringComparison.Ordinal));
            Assert.Contains(spawnOps, s => s.Contains("StripDiegeticVisualComponents", StringComparison.Ordinal));

            // 5. Confirm ZERO System.Collections.Generic.Queue<T> anywhere in the compiled assembly
            foreach (TypeDefinition type in modAssembly.MainModule.Types)
            {
                AssertNoQueueRecursive(type);
            }
        }

        [Fact]
        public void FormatLiveVenueReadinessLine_FormatsBiomeElevationWardNearestVillageAndPlacementCleanly()
        {
            string wardClearWithVillage = DeathrunGroundedMath.FormatLiveVenueReadinessLine(
                "Meadows",
                42.6f,
                wardClear: true,
                nearestVillageName: "WoodVillage1",
                nearestVillageDistMeters: 318.4f,
                placementMode: "Grounded");

            Assert.DoesNotContain("\n", wardClearWithVillage, StringComparison.Ordinal);
            Assert.Contains("Meadows", wardClearWithVillage, StringComparison.Ordinal);
            Assert.Contains("Y=42.6m", wardClearWithVillage, StringComparison.Ordinal);
            Assert.Contains("Ward Clear", wardClearWithVillage, StringComparison.Ordinal);
            Assert.Contains("WoodVillage1", wardClearWithVillage, StringComparison.Ordinal);
            Assert.Contains("318m", wardClearWithVillage, StringComparison.Ordinal);
            Assert.Contains("Grounded", wardClearWithVillage, StringComparison.Ordinal);

            string wardProtectedNoVillage = DeathrunGroundedMath.FormatLiveVenueReadinessLine(
                "BlackForest",
                58.0f,
                wardClear: false,
                nearestVillageName: string.Empty,
                nearestVillageDistMeters: -1f,
                placementMode: "OpenWorld");

            Assert.DoesNotContain("\n", wardProtectedNoVillage, StringComparison.Ordinal);
            Assert.Contains("BlackForest", wardProtectedNoVillage, StringComparison.Ordinal);
            Assert.Contains("Ward Protected (<150m)", wardProtectedNoVillage, StringComparison.Ordinal);
            Assert.Contains("Nearest Village: None", wardProtectedNoVillage, StringComparison.Ordinal);
            Assert.Contains("OpenWorld", wardProtectedNoVillage, StringComparison.Ordinal);

            // Null/NaN/unknown fallback resilience
            string fallbackLine = DeathrunGroundedMath.FormatLiveVenueReadinessLine(
                string.Empty,
                float.NaN,
                wardClear: true,
                nearestVillageName: "DraugrVillage",
                nearestVillageDistMeters: float.PositiveInfinity,
                placementMode: "invalid-mode");

            Assert.Contains("Unknown", fallbackLine, StringComparison.Ordinal);
            Assert.Contains("Y=0.0m", fallbackLine, StringComparison.Ordinal);
            Assert.Contains("Nearest Village: None", fallbackLine, StringComparison.Ordinal);
            Assert.Contains(DeathrunGroundedMath.PlacementModeGrounded, fallbackLine, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(DeathrunGameMode.LokisGauntlet, DeathrunRole.Runner, "RUNNER", "[L]")]
        [InlineData(DeathrunGameMode.LokisGauntlet, DeathrunRole.Loki, "LOKI", "[E]")]
        [InlineData(DeathrunGameMode.DraugrSiege, DeathrunRole.Survivor, "DEFENDER", "[E]")]
        [InlineData(DeathrunGameMode.DraugrSiege, DeathrunRole.Undead, "UNDEAD", "[;]")]
        [InlineData(DeathrunGameMode.KnockbackDerby, DeathrunRole.DerbySkater, "KNOCKBACK DERBY", "[L]")]
        [InlineData(DeathrunGameMode.RunicSpleef, DeathrunRole.DerbySkater, "RUNIC SPLEEF", "[L]")]
        [InlineData(DeathrunGameMode.HotPotato, DeathrunRole.DerbySkater, "SURTLING HOT POTATO", "[L]")]
        [InlineData(DeathrunGameMode.LokisGauntlet, DeathrunRole.Spectator, "SPECTATOR", "[RMB]")]
        public void FormatRoleObjectiveCue_ReturnsCrispOneLineNewcomerCueAcrossAllModesAndRoles(
            DeathrunGameMode mode,
            DeathrunRole role,
            string expectedLeadToken,
            string expectedKeyToken)
        {
            string cue = DeathrunHudObjectiveHelper.FormatRoleObjectiveCue(mode, role);

            Assert.False(string.IsNullOrWhiteSpace(cue));
            Assert.DoesNotContain("\n", cue, StringComparison.Ordinal);
            Assert.DoesNotContain("\r", cue, StringComparison.Ordinal);
            Assert.Contains(expectedLeadToken, cue, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(expectedKeyToken, cue, StringComparison.Ordinal);
            Assert.True(cue.Length <= 140, $"Objective cue should stay crisp for 3s readability, got length {cue.Length}: '{cue}'");
        }

        [Fact]
        public void CompiledMod_HasThrottledLiveVenueReadiness_RoleObjectiveStrip_FullInputSuppression_AndZeroQueue()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            // 1. DeathrunGroundedLocator.TryFindRealValheimVillage & IsPositionClearOfPrivateAreaWards exist
            TypeDefinition? locatorType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunGroundedLocator");
            Assert.NotNull(locatorType);
            Assert.Contains(locatorType!.Methods, m => m.Name == "TryFindRealValheimVillage" && m.IsPublic);
            Assert.Contains(locatorType.Methods, m => m.Name == "IsPositionClearOfPrivateAreaWards" && m.IsPublic);

            // 2. DeathrunHostMenuModal refreshes readiness with Time.unscaledTime + FormatLiveVenueReadinessLine + TryFindRealValheimVillage
            TypeDefinition? hostModal = modAssembly.MainModule.GetType("ValheimDeathrun.UI.DeathrunHostMenuModal");
            Assert.NotNull(hostModal);

            MethodDefinition? refreshVenue = hostModal!.Methods.FirstOrDefault(m => m.Name == "RefreshLiveVenueReadinessIfDue");
            Assert.NotNull(refreshVenue);
            var refreshOps = refreshVenue!.Body.Instructions
                .Where(i => i.Operand != null)
                .Select(i => i.Operand.ToString() ?? string.Empty)
                .ToList();
            Assert.Contains(refreshOps, s => s.Contains("get_unscaledTime", StringComparison.Ordinal));
            Assert.Contains(refreshOps, s => s.Contains("TryFindRealValheimVillage", StringComparison.Ordinal));
            Assert.Contains(refreshOps, s => s.Contains("IsPositionClearOfPrivateAreaWards", StringComparison.Ordinal));
            Assert.Contains(refreshOps, s => s.Contains("FormatLiveVenueReadinessLine", StringComparison.Ordinal));

            // 3. DeathrunHostMenuModal.IsVanillaUiBlockingInput covers Console, Chat, TextInput, Minimap, and Menu
            MethodDefinition? inputGuard = hostModal.Methods.FirstOrDefault(m => m.Name == "IsVanillaUiBlockingInput");
            Assert.NotNull(inputGuard);
            var guardOps = inputGuard!.Body.Instructions
                .Where(i => i.Operand != null)
                .Select(i => i.Operand.ToString() ?? string.Empty)
                .ToList();
            Assert.Contains(guardOps, s => s.Contains("Console::IsVisible", StringComparison.Ordinal));
            Assert.Contains(guardOps, s => s.Contains("Chat::HasFocus", StringComparison.Ordinal));
            Assert.Contains(guardOps, s => s.Contains("TextInput::IsVisible", StringComparison.Ordinal));
            Assert.Contains(guardOps, s => s.Contains("Minimap::IsOpen", StringComparison.Ordinal));
            Assert.Contains(guardOps, s => s.Contains("Menu::IsVisible", StringComparison.Ordinal));

            // 4. DeathrunHudOverlay surfaces DeathrunHudObjectiveHelper.FormatRoleObjectiveCue
            TypeDefinition? hudOverlay = modAssembly.MainModule.GetType("ValheimDeathrun.UI.DeathrunHudOverlay");
            Assert.NotNull(hudOverlay);
            bool hudUsesObjectiveCue = hudOverlay!.Methods
                .Where(m => m.HasBody)
                .SelectMany(m => m.Body.Instructions)
                .Any(i => i.Operand is MethodReference mr && string.Equals(mr.Name, "FormatRoleObjectiveCue", StringComparison.Ordinal));
            Assert.True(hudUsesObjectiveCue, "DeathrunHudOverlay must surface DeathrunHudObjectiveHelper.FormatRoleObjectiveCue.");

            // 5. Zero Queue<T> anywhere in compiled assembly
            foreach (TypeDefinition type in modAssembly.MainModule.Types)
            {
                AssertNoQueueRecursive(type);
            }
        }

        private static void AssertNoQueueRecursive(TypeDefinition type)
        {
            foreach (FieldDefinition f in type.Fields)
            {
                Assert.DoesNotContain("System.Collections.Generic.Queue", f.FieldType.FullName, StringComparison.Ordinal);
            }

            foreach (MethodDefinition m in type.Methods)
            {
                if (!m.HasBody) continue;
                foreach (VariableDefinition v in m.Body.Variables)
                {
                    Assert.DoesNotContain("System.Collections.Generic.Queue", v.VariableType.FullName, StringComparison.Ordinal);
                }

                foreach (Instruction instr in m.Body.Instructions)
                {
                    string opText = instr.Operand?.ToString() ?? string.Empty;
                    Assert.DoesNotContain("System.Collections.Generic.Queue", opText, StringComparison.Ordinal);
                }
            }

            foreach (TypeDefinition nested in type.NestedTypes)
            {
                AssertNoQueueRecursive(nested);
            }
        }

        private static string GetDefaultCoursesDir()
        {
            string repoRoot = HookCheckTests.FindRepoRoot();
            return Path.Combine(repoRoot, "src", "ValheimDeathrun", "Arena", "DefaultCourses");
        }
    }
}
