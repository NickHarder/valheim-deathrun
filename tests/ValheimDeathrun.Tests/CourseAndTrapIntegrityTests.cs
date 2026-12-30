#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mono.Cecil;
using ValheimDeathrun.Core;
using Xunit;

namespace ValheimDeathrun.Tests
{
    public class CourseAndTrapIntegrityTests
    {
        private static readonly string[] ExpectedCourses =
        {
            // 5 Loki's Gauntlet
            "BifrostRun",
            "AshlandsForgeRun",
            "DeepNorthGlacierRun",
            "MistlandsSpireRun",
            "SunkenCryptRun",
            // 4 Draugr Barricade Siege
            "MeadhallHoldout",
            "AshlandsCharredBastion",
            "MistlandsDvergrKeep",
            "DeepNorthFrosthold",
            // 4 Knockback Derby / Runic Spleef / Hot Potato
            "GlacierDerbyGrid",
            "AshlandsMagmaDonut",
            "BifrostIslandPads",
            "DeepNorthShatterRink"
        };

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

        private static readonly HashSet<string> WalkableFloorPrefabs =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "stone_floor",
                "stone_floor_2x2",
                "Piece_grausten_floor_2x2",
                "grausten_floor_2x2",
                "blackmarble_floor",
                "blackmarble_floor_large",
                "wood_floor",
                "wood_floor_1x1",
                "ashwood_floor",
                "piece_icecube",
                "iron_grate"
            };

        [Theory]
        [InlineData("BifrostRun", DeathrunGameMode.LokisGauntlet)]
        [InlineData("AshlandsForgeRun", DeathrunGameMode.LokisGauntlet)]
        [InlineData("DeepNorthGlacierRun", DeathrunGameMode.LokisGauntlet)]
        [InlineData("MistlandsSpireRun", DeathrunGameMode.LokisGauntlet)]
        [InlineData("SunkenCryptRun", DeathrunGameMode.LokisGauntlet)]
        [InlineData("MeadhallHoldout", DeathrunGameMode.DraugrSiege)]
        [InlineData("AshlandsCharredBastion", DeathrunGameMode.DraugrSiege)]
        [InlineData("MistlandsDvergrKeep", DeathrunGameMode.DraugrSiege)]
        [InlineData("DeepNorthFrosthold", DeathrunGameMode.DraugrSiege)]
        [InlineData("GlacierDerbyGrid", DeathrunGameMode.KnockbackDerby)]
        [InlineData("AshlandsMagmaDonut", DeathrunGameMode.KnockbackDerby)]
        [InlineData("BifrostIslandPads", DeathrunGameMode.KnockbackDerby)]
        [InlineData("DeepNorthShatterRink", DeathrunGameMode.KnockbackDerby)]
        public void BuiltInCourse_ExistsOnDisk_PassesValidation_AndMatchesEmbeddedDllResource(
            string course,
            DeathrunGameMode expectedMode)
        {
            string coursesDir = GetDefaultCoursesDir();
            string bpPath = Path.Combine(coursesDir, course + ".blueprint");
            string sidecarPath = Path.Combine(coursesDir, course + ".traps.json");

            Assert.True(File.Exists(bpPath), $"Missing course blueprint on disk: {bpPath}");
            Assert.True(File.Exists(sidecarPath), $"Missing course sidecar JSON on disk: {sidecarPath}");

            string bpText = File.ReadAllText(bpPath, Encoding.UTF8);
            string sidecarJson = File.ReadAllText(sidecarPath, Encoding.UTF8);

            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(bpText, course);
            CourseSidecarData? sidecar = CourseValidationEngine.ParseSidecarJson(sidecarJson);

            Assert.NotNull(sidecar);
            Assert.Equal(course, sidecar!.CourseName, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(expectedMode, sidecar.Mode);

            bool valid = CourseValidationEngine.ValidateCourse(bp, sidecar, out List<string> errors);
            Assert.True(
                valid,
                $"Course '{course}' failed CourseValidationEngine.ValidateCourse:\n" + string.Join("\n", errors));

            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });
            List<EmbeddedResource> embedded = modAssembly.MainModule.Resources
                .OfType<EmbeddedResource>()
                .ToList();

            foreach (string ext in new[] { ".blueprint", ".traps.json" })
            {
                string fileName = course + ext;
                string diskPath = Path.Combine(coursesDir, fileName);
                EmbeddedResource? res = embedded.FirstOrDefault(r =>
                    r.Name.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(r.Name, fileName, StringComparison.OrdinalIgnoreCase));

                Assert.True(
                    res != null,
                    $"Expected EmbeddedResource ending with '.{fileName}' in ValheimDeathrun.dll.");

                Assert.Equal(File.ReadAllBytes(diskPath), res!.GetResourceData());
            }
        }

        [Fact]
        public void AllThirteenBuiltInCourses_HaveExactExpectedCountsByMode()
        {
            Assert.Equal(13, ExpectedCourses.Length);
            Assert.Equal(5, GauntletCourses.Length);
            Assert.Equal(4, SiegeCourses.Length);
            Assert.Equal(4, DerbyCourses.Length);
            Assert.Equal(13, ExpectedCourses.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }

        [Theory]
        [InlineData("MeadhallHoldout")]
        [InlineData("AshlandsCharredBastion")]
        [InlineData("MistlandsDvergrKeep")]
        [InlineData("DeepNorthFrosthold")]
        public void SiegeArena_HasContinuousWalkableCauseways_FromAllSpawnsAndExtractionToHoldout(string siegeCourse)
        {
            string coursesDir = GetDefaultCoursesDir();
            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(coursesDir, siegeCourse + ".blueprint"), Encoding.UTF8),
                siegeCourse);
            CourseSidecarData sidecar = LoadSidecar(coursesDir, siegeCourse);

            Assert.Equal(DeathrunGameMode.DraugrSiege, sidecar.Mode);
            Assert.True(
                sidecar.SiegeSpawnPoints.Count >= 6,
                $"Siege arena '{siegeCourse}' must define >= 6 SiegeSpawnPoints, found {sidecar.SiegeSpawnPoints.Count}.");
            Assert.True(
                Vec3Data.Distance(sidecar.ExtractionOffset, sidecar.RunnerSpawn) >= 18.0f,
                $"Siege arena '{siegeCourse}' ExtractionOffset must be >= 18m from RunnerSpawn.");

            var floorTiles = bp.Pieces
                .Where(p => WalkableFloorPrefabs.Contains(p.PrefabName))
                .ToList();
            Assert.True(floorTiles.Count >= 80, $"Siege arena '{siegeCourse}' must have substantial walkable deck (>= 80 floor tiles), found {floorTiles.Count}.");

            int FindNearestFloorIndex(Vec3Data target)
            {
                int bestIdx = -1;
                float bestDistSq = float.MaxValue;
                for (int i = 0; i < floorTiles.Count; i++)
                {
                    float dx = floorTiles[i].PosX - target.X;
                    float dy = floorTiles[i].PosY - target.Y;
                    float dz = floorTiles[i].PosZ - target.Z;
                    float dSq = (dx * dx) + (dy * dy) + (dz * dz);
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestIdx = i;
                    }
                }
                return bestIdx;
            }

            // List<int> cursor BFS (ZERO Queue<T>) verifying continuous walkable deck (step <= 3.0m XZ, |dY| <= 1.5m)
            int holdoutIdx = FindNearestFloorIndex(sidecar.RunnerSpawn);
            Assert.True(holdoutIdx >= 0, $"No floor tile near RunnerSpawn on '{siegeCourse}'.");

            var visited = new bool[floorTiles.Count];
            var frontier = new List<int>(floorTiles.Count);
            visited[holdoutIdx] = true;
            frontier.Add(holdoutIdx);

            int cursor = 0;
            while (cursor < frontier.Count)
            {
                int u = frontier[cursor++];
                BlueprintPieceRow tileU = floorTiles[u];

                for (int v = 0; v < floorTiles.Count; v++)
                {
                    if (visited[v]) continue;
                    BlueprintPieceRow tileV = floorTiles[v];
                    if (Math.Abs(tileV.PosY - tileU.PosY) > 1.5f) continue;

                    float dx = tileV.PosX - tileU.PosX;
                    float dz = tileV.PosZ - tileU.PosZ;
                    if (((dx * dx) + (dz * dz)) <= (3.0f * 3.0f))
                    {
                        visited[v] = true;
                        frontier.Add(v);
                    }
                }
            }

            for (int i = 0; i < sidecar.SiegeSpawnPoints.Count; i++)
            {
                Vec3Data sp = sidecar.SiegeSpawnPoints[i];
                int spIdx = FindNearestFloorIndex(sp);
                Assert.True(
                    spIdx >= 0 && visited[spIdx],
                    $"Siege arena '{siegeCourse}': SiegeSpawnPoint[{i}] at {sp} is NOT connected by a continuous walkable causeway to holdout RunnerSpawn!");
            }

            int extIdx = FindNearestFloorIndex(sidecar.ExtractionOffset);
            Assert.True(
                extIdx >= 0 && visited[extIdx],
                $"Siege arena '{siegeCourse}': ExtractionOffset at {sidecar.ExtractionOffset} is NOT connected by a continuous walkable causeway to holdout RunnerSpawn!");
        }

        [Theory]
        [InlineData("GlacierDerbyGrid", DerbyGridLayoutKind.Standard)]
        [InlineData("AshlandsMagmaDonut", DerbyGridLayoutKind.MagmaDonut)]
        [InlineData("BifrostIslandPads", DerbyGridLayoutKind.BifrostIslands)]
        [InlineData("DeepNorthShatterRink", DerbyGridLayoutKind.ShatterRink)]
        public void DerbySkyGridArena_HasPerimeterOutsideGridFootprint_AndValidLayout(
            string derbyCourse,
            DerbyGridLayoutKind expectedLayout)
        {
            string coursesDir = GetDefaultCoursesDir();
            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(coursesDir, derbyCourse + ".blueprint"), Encoding.UTF8),
                derbyCourse);
            CourseSidecarData sidecar = LoadSidecar(coursesDir, derbyCourse);

            Assert.Equal(DeathrunGameMode.KnockbackDerby, sidecar.Mode);
            Assert.Equal(expectedLayout, DerbyGridSimulation.ResolveLayoutKind(derbyCourse));

            // All amphitheater blueprint pieces must sit outside the 33m x 33m sky grid playfield ([-22, +22] XZ)
            foreach (BlueprintPieceRow piece in bp.Pieces)
            {
                float chebyshevXz = Math.Max(Math.Abs(piece.PosX), Math.Abs(piece.PosZ));
                Assert.True(
                    chebyshevXz >= 22.0f,
                    $"Derby arena '{derbyCourse}' piece '{piece.PrefabName}' at ({piece.PosX},{piece.PosY},{piece.PosZ}) intrudes into [-22,+22] sky grid playfield.");
            }
        }

        [Theory]
        [InlineData("MistlandsSpireRun")]
        [InlineData("SunkenCryptRun")]
        [InlineData("AshlandsCharredBastion")]
        [InlineData("MistlandsDvergrKeep")]
        [InlineData("DeepNorthFrosthold")]
        [InlineData("AshlandsMagmaDonut")]
        [InlineData("BifrostIslandPads")]
        [InlineData("DeepNorthShatterRink")]
        public void NewPhase3Blueprints_UseCanonicalValheim10Prefabs_ZeroLegacyGraustenOrWoodWall(string courseName)
        {
            string coursesDir = GetDefaultCoursesDir();
            ParsedBlueprint bp = CourseValidationEngine.ParseBlueprint(
                File.ReadAllText(Path.Combine(coursesDir, courseName + ".blueprint"), Encoding.UTF8),
                courseName);

            Assert.NotEmpty(bp.Pieces);
            foreach (BlueprintPieceRow p in bp.Pieces)
            {
                Assert.False(
                    p.PrefabName.StartsWith("grausten_", StringComparison.Ordinal),
                    $"Phase-3 blueprint '{courseName}' must use capital-P 'Piece_grausten_*', found '{p.PrefabName}'.");
                Assert.False(
                    string.Equals(p.PrefabName, "wood_wall", StringComparison.OrdinalIgnoreCase),
                    $"Phase-3 blueprint '{courseName}' must use canonical 'woodwall' (no underscore), found '{p.PrefabName}'.");
            }
        }

        [Fact]
        public void GauntletCourses_CoverAllSixValheim10TrapArchetypes_AndGrappleAnchors()
        {
            string coursesDir = GetDefaultCoursesDir();
            var coveredArchetypes = new HashSet<TrapArchetype>();

            foreach (string course in GauntletCourses)
            {
                CourseSidecarData sidecar = LoadSidecar(coursesDir, course);
                Assert.Equal(DeathrunGameMode.LokisGauntlet, sidecar.Mode);
                Assert.NotEmpty(sidecar.Traps);
                Assert.NotEmpty(sidecar.Waypoints);
                Assert.NotEmpty(sidecar.Checkpoints);

                foreach (TrapStationDef trap in sidecar.Traps)
                {
                    coveredArchetypes.Add(trap.Archetype);
                }
            }

            foreach (TrapArchetype archetype in Enum.GetValues(typeof(TrapArchetype)))
            {
                Assert.True(
                    coveredArchetypes.Contains(archetype),
                    $"TrapArchetype.{archetype} is not covered by any of the 5 Gauntlet courses ({string.Join(", ", GauntletCourses)}).");
            }

            CourseSidecarData mistlands = LoadSidecar(coursesDir, "MistlandsSpireRun");
            Assert.True(mistlands.GrappleAnchors.Count >= 2, "MistlandsSpireRun should define >= 2 vertical chasm grapple anchors.");
        }

        [Fact]
        public void DeepNorthGlacierRun_HasIceZones_AndSnowRollerCrusherTrap()
        {
            string coursesDir = GetDefaultCoursesDir();
            CourseSidecarData sidecar = LoadSidecar(coursesDir, "DeepNorthGlacierRun");

            Assert.Equal(DeathrunGameMode.LokisGauntlet, sidecar.Mode);
            Assert.NotEmpty(sidecar.IceZones);
            Assert.Contains(
                sidecar.Traps,
                t => t.Archetype == TrapArchetype.RollingCrushers && t.UseSnowRoller);
        }

        [Fact]
        public void DeepNorthFrosthold_HasSiegeIceZone_AndValidExtraction()
        {
            string coursesDir = GetDefaultCoursesDir();
            CourseSidecarData sidecar = LoadSidecar(coursesDir, "DeepNorthFrosthold");

            Assert.Equal(DeathrunGameMode.DraugrSiege, sidecar.Mode);
            Assert.NotEmpty(sidecar.IceZones);
            Assert.True(sidecar.SiegeSpawnPoints.Count >= 6);
        }

        [Fact]
        public void CourseValidationEngine_RejectsDisallowedPrefabs_OutOfBounds_AndInvalidModes()
        {
            var validPieces = new List<BlueprintPieceRow>();
            for (int i = 0; i < CourseValidationEngine.MinPieceCount; i++)
            {
                validPieces.Add(new BlueprintPieceRow
                {
                    PrefabName = "blackmarble_floor",
                    PosX = i * 2f - 10f,
                    PosY = 0f,
                    PosZ = 0f
                });
            }

            var badPrefabBp = new ParsedBlueprint
            {
                Name = "BadPrefabCourse",
                Pieces = new List<BlueprintPieceRow>(validPieces)
            };
            badPrefabBp.Pieces[0] = new BlueprintPieceRow { PrefabName = "Eikthyr", PosX = 0f, PosY = 0f, PosZ = 0f };
            var gauntletSidecar = new CourseSidecarData
            {
                CourseName = "BadPrefabCourse",
                Mode = DeathrunGameMode.LokisGauntlet,
                Traps = new List<TrapStationDef>
                {
                    new TrapStationDef
                    {
                        TrapId = "t1",
                        Archetype = TrapArchetype.DrawbridgeDrop,
                        LeverOffset = new Vec3Data(8f, 6f, 0f),
                        EffectOffset = new Vec3Data(0f, 0f, 0f),
                        TriggerRadius = 4f
                    }
                }
            };

            Assert.False(CourseValidationEngine.ValidateCourse(badPrefabBp, gauntletSidecar, out List<string> errs1));
            Assert.Contains(errs1, e => e.Contains("Eikthyr", StringComparison.OrdinalIgnoreCase));

            var oobBp = new ParsedBlueprint
            {
                Name = "OutOfBoundsCourse",
                Pieces = new List<BlueprintPieceRow>(validPieces)
            };
            oobBp.Pieces[1] = new BlueprintPieceRow { PrefabName = "wood_floor", PosX = 120f, PosY = 0f, PosZ = 0f };
            Assert.False(CourseValidationEngine.ValidateCourse(oobBp, gauntletSidecar, out List<string> errs2));
            Assert.Contains(errs2, e => e.Contains("bounds", StringComparison.OrdinalIgnoreCase));

            var emptyGauntlet = new CourseSidecarData
            {
                CourseName = "EmptyGauntlet",
                Mode = DeathrunGameMode.LokisGauntlet
            };
            var okBp = new ParsedBlueprint { Name = "EmptyGauntlet", Pieces = validPieces };
            Assert.False(CourseValidationEngine.ValidateCourse(okBp, emptyGauntlet, out List<string> errs3));
            Assert.Contains(errs3, e => e.Contains("trap", StringComparison.OrdinalIgnoreCase));

            var emptySiege = new CourseSidecarData
            {
                CourseName = "EmptySiege",
                Mode = DeathrunGameMode.DraugrSiege
            };
            Assert.False(CourseValidationEngine.ValidateCourse(okBp, emptySiege, out List<string> errs4));
            Assert.Contains(errs4, e => e.Contains("SiegeSpawnPoint", StringComparison.OrdinalIgnoreCase));

            var dupTrapSidecar = new CourseSidecarData
            {
                CourseName = "DupTrapCourse",
                Mode = DeathrunGameMode.LokisGauntlet,
                Traps = new List<TrapStationDef>
                {
                    new TrapStationDef { TrapId = "dup_1", Archetype = TrapArchetype.TrollSpringTrap, TriggerRadius = 3f },
                    new TrapStationDef { TrapId = "dup_1", Archetype = TrapArchetype.AshlandsFlameJet, TriggerRadius = 3f }
                }
            };
            Assert.False(CourseValidationEngine.ValidateCourse(okBp, dupTrapSidecar, out List<string> errs5));
            Assert.Contains(errs5, e => e.Contains("Duplicate TrapId", StringComparison.OrdinalIgnoreCase));
        }

        private static string GetDefaultCoursesDir()
        {
            string repoRoot = HookCheckTests.FindRepoRoot();
            return Path.Combine(repoRoot, "src", "ValheimDeathrun", "Arena", "DefaultCourses");
        }

        private static CourseSidecarData LoadSidecar(string coursesDir, string courseName)
        {
            string path = Path.Combine(coursesDir, courseName + ".traps.json");
            Assert.True(File.Exists(path), $"Missing sidecar file: {path}");
            string json = File.ReadAllText(path, Encoding.UTF8);
            CourseSidecarData? sidecar = CourseValidationEngine.ParseSidecarJson(json);
            Assert.NotNull(sidecar);
            return sidecar!;
        }
    }
}
