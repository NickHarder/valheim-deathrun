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
            "BifrostRun",
            "AshlandsForgeRun",
            "DeepNorthGlacierRun",
            "MeadhallHoldout",
            "GlacierDerbyGrid"
        };

        private static readonly string[] GauntletCourses =
        {
            "BifrostRun",
            "AshlandsForgeRun",
            "DeepNorthGlacierRun"
        };

        [Fact]
        public void AllFiveCourses_ExistOnDisk_AndPassCourseValidationEngine()
        {
            string coursesDir = GetDefaultCoursesDir();
            Assert.True(Directory.Exists(coursesDir), $"DefaultCourses directory not found: {coursesDir}");

            foreach (string course in ExpectedCourses)
            {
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

                bool valid = CourseValidationEngine.ValidateCourse(bp, sidecar, out List<string> errors);
                Assert.True(
                    valid,
                    $"Course '{course}' failed CourseValidationEngine.ValidateCourse:\n" + string.Join("\n", errors));
            }
        }

        [Fact]
        public void AllFiveCourses_AreEmbeddedInsideCompiledDll_WithExactDiskParity()
        {
            string coursesDir = GetDefaultCoursesDir();
            var (modPath, _) = HookCheckTests.LocateArtifacts();

            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });
            List<EmbeddedResource> embedded = modAssembly.MainModule.Resources
                .OfType<EmbeddedResource>()
                .ToList();

            foreach (string course in ExpectedCourses)
            {
                foreach (string ext in new[] { ".blueprint", ".traps.json" })
                {
                    string fileName = course + ext;
                    string diskPath = Path.Combine(coursesDir, fileName);
                    Assert.True(File.Exists(diskPath), $"Missing disk file: {diskPath}");

                    EmbeddedResource? res = embedded.FirstOrDefault(r =>
                        r.Name.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(r.Name, fileName, StringComparison.OrdinalIgnoreCase));

                    Assert.True(
                        res != null,
                        $"Expected EmbeddedResource ending with '.{fileName}' in ValheimDeathrun.dll. Found: [{string.Join(", ", embedded.Select(e => e.Name))}]");

                    byte[] diskBytes = File.ReadAllBytes(diskPath);
                    byte[] embeddedBytes = res!.GetResourceData();
                    Assert.Equal(diskBytes, embeddedBytes);
                }
            }
        }

        [Fact]
        public void GauntletCourses_CoverAllSixValheim10TrapArchetypes()
        {
            string coursesDir = GetDefaultCoursesDir();
            var coveredArchetypes = new HashSet<TrapArchetype>();

            foreach (string course in GauntletCourses)
            {
                CourseSidecarData sidecar = LoadSidecar(coursesDir, course);
                Assert.Equal(DeathrunGameMode.LokisGauntlet, sidecar.Mode);
                Assert.NotEmpty(sidecar.Traps);
                Assert.NotEmpty(sidecar.Waypoints);

                foreach (TrapStationDef trap in sidecar.Traps)
                {
                    coveredArchetypes.Add(trap.Archetype);
                }
            }

            foreach (TrapArchetype archetype in Enum.GetValues(typeof(TrapArchetype)))
            {
                Assert.True(
                    coveredArchetypes.Contains(archetype),
                    $"TrapArchetype.{archetype} is not covered by any of the 3 Gauntlet courses ({string.Join(", ", GauntletCourses)}).");
            }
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
        public void MeadhallHoldout_IsDraugrSiege_WithSiegeSpawnPoints_AndExtractionOffset()
        {
            string coursesDir = GetDefaultCoursesDir();
            CourseSidecarData sidecar = LoadSidecar(coursesDir, "MeadhallHoldout");

            Assert.Equal(DeathrunGameMode.DraugrSiege, sidecar.Mode);
            Assert.NotEmpty(sidecar.SiegeSpawnPoints);
            Assert.True(
                Vec3Data.Distance(sidecar.ExtractionOffset, sidecar.RunnerSpawn) > 1.0f ||
                Vec3Data.Distance(sidecar.ExtractionOffset, Vec3Data.Zero) > 1.0f,
                $"MeadhallHoldout must define a valid ExtractionOffset away from start (ExtractionOffset={sidecar.ExtractionOffset}, RunnerSpawn={sidecar.RunnerSpawn}).");
        }

        [Fact]
        public void GlacierDerbyGrid_IsKnockbackDerby()
        {
            string coursesDir = GetDefaultCoursesDir();
            CourseSidecarData sidecar = LoadSidecar(coursesDir, "GlacierDerbyGrid");

            Assert.Equal(DeathrunGameMode.KnockbackDerby, sidecar.Mode);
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

            // 1. Disallowed prefab (boss / spawner)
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

            // 2. Out-of-bounds piece coordinate
            var oobBp = new ParsedBlueprint
            {
                Name = "OutOfBoundsCourse",
                Pieces = new List<BlueprintPieceRow>(validPieces)
            };
            oobBp.Pieces[1] = new BlueprintPieceRow { PrefabName = "wood_floor", PosX = 120f, PosY = 0f, PosZ = 0f };
            Assert.False(CourseValidationEngine.ValidateCourse(oobBp, gauntletSidecar, out List<string> errs2));
            Assert.Contains(errs2, e => e.Contains("bounds", StringComparison.OrdinalIgnoreCase));

            // 3. Gauntlet with zero traps
            var emptyGauntlet = new CourseSidecarData
            {
                CourseName = "EmptyGauntlet",
                Mode = DeathrunGameMode.LokisGauntlet
            };
            var okBp = new ParsedBlueprint { Name = "EmptyGauntlet", Pieces = validPieces };
            Assert.False(CourseValidationEngine.ValidateCourse(okBp, emptyGauntlet, out List<string> errs3));
            Assert.Contains(errs3, e => e.Contains("trap", StringComparison.OrdinalIgnoreCase));

            // 4. DraugrSiege with zero SiegeSpawnPoints
            var emptySiege = new CourseSidecarData
            {
                CourseName = "EmptySiege",
                Mode = DeathrunGameMode.DraugrSiege
            };
            Assert.False(CourseValidationEngine.ValidateCourse(okBp, emptySiege, out List<string> errs4));
            Assert.Contains(errs4, e => e.Contains("SiegeSpawnPoint", StringComparison.OrdinalIgnoreCase));

            // 5. Duplicate TrapId rejection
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
