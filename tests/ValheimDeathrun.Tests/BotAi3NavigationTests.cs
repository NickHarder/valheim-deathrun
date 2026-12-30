#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ValheimDeathrun.Core;
using Xunit;

namespace ValheimDeathrun.Tests
{
    public class BotAi3NavigationTests
    {
        private sealed class StaticResolver : BaseAssemblyResolver
        {
            private readonly DefaultAssemblyResolver _inner = new DefaultAssemblyResolver();
            private readonly Dictionary<string, AssemblyDefinition> _cache =
                new Dictionary<string, AssemblyDefinition>(StringComparer.OrdinalIgnoreCase);
            private readonly string[] _dirs;

            public StaticResolver(params string[] dirs)
            {
                _dirs = dirs.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                foreach (var d in _dirs)
                {
                    _inner.AddSearchDirectory(d);
                }
            }

            public override AssemblyDefinition Resolve(AssemblyNameReference name)
                => Resolve(name, new ReaderParameters { AssemblyResolver = this, ReadSymbols = false });

            public override AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
            {
                if (_cache.TryGetValue(name.Name, out var cached))
                {
                    return cached;
                }

                foreach (var dir in _dirs)
                {
                    string candidate = Path.Combine(dir, name.Name + ".dll");
                    if (File.Exists(candidate))
                    {
                        var asm = AssemblyDefinition.ReadAssembly(
                            candidate,
                            new ReaderParameters { AssemblyResolver = this, ReadSymbols = false });
                        _cache[name.Name] = asm;
                        return asm;
                    }
                }

                var resolved = _inner.Resolve(name, parameters);
                if (resolved != null)
                {
                    _cache[name.Name] = resolved;
                }

                return resolved!;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    foreach (var asm in _cache.Values)
                    {
                        asm.Dispose();
                    }

                    _cache.Clear();
                    _inner.Dispose();
                }

                base.Dispose(disposing);
            }
        }

        private static IEnumerable<TypeDefinition> CollectAllTypes(ModuleDefinition module)
        {
            var stack = new Stack<TypeDefinition>();
            foreach (var t in module.Types)
            {
                stack.Push(t);
            }

            while (stack.Count > 0)
            {
                var current = stack.Pop();
                yield return current;
                foreach (var nested in current.NestedTypes)
                {
                    stack.Push(nested);
                }
            }
        }

        private static float AngleBetweenHorizontalDeg(Vec3Data a, Vec3Data b)
        {
            Vec3Data na = DeathrunBotNavMath.NormalizeHorizontal(a);
            Vec3Data nb = DeathrunBotNavMath.NormalizeHorizontal(b);
            float dot = (na.X * nb.X) + (na.Z * nb.Z);
            if (dot > 1f) dot = 1f;
            if (dot < -1f) dot = -1f;
            return (float)(Math.Acos(dot) * (180.0 / Math.PI));
        }

        // 1. Dual-Layer Ground, Viaduct & Stair Snapping (ComputeSmoothedVerticalSnap)
        [Fact]
        public void ComputeSmoothedVerticalSnap_ClimbsStairsWithin14m_AndIgnoresOverheadCeilingsAbove18m()
        {
            // Village stair step-up: currentY=40.0m, stair tread at 40.9m (+0.9m <= 1.4m), dirt below at 39.9m
            float y = 40.0f;
            bool grounded = true;
            float resolved = 0f;
            for (int i = 0; i < 12; i++)
            {
                y = DeathrunBotNavMath.ComputeSmoothedVerticalSnap(
                    currentY: y,
                    verticalVelocity: 0f,
                    wasGrounded: grounded,
                    hasPieceHit: true,
                    pieceHitY: 40.9f,
                    hasTerrainGround: true,
                    terrainGroundY: 39.9f,
                    dt: 0.02f,
                    out grounded,
                    out resolved);
            }

            Assert.True(grounded);
            Assert.Equal(40.9f, resolved, 2);
            Assert.True(y > 40.85f && y <= 40.91f, $"Expected smooth convergence onto 40.9m stair tread, got {y}.");

            // Overhead roof ceiling at +3.1m (> 1.8m) must be ignored in favor of terrain at 40.0m
            float underRoofY = DeathrunBotNavMath.ComputeSmoothedVerticalSnap(
                currentY: 40.05f,
                verticalVelocity: 0f,
                wasGrounded: true,
                hasPieceHit: true,
                pieceHitY: 43.15f,
                hasTerrainGround: true,
                terrainGroundY: 40.0f,
                dt: 0.05f,
                out bool underRoofGrounded,
                out float underRoofSurface);

            Assert.True(underRoofGrounded);
            Assert.Equal(40.0f, underRoofSurface, 2);
            Assert.True(underRoofY <= 40.05f && underRoofY >= 39.99f);

            // Ledge taller than MaxStepUpHeightMeters (1.4m) is rejected
            float tallLedgeY = DeathrunBotNavMath.ComputeSmoothedVerticalSnap(
                currentY: 40.0f,
                verticalVelocity: 0f,
                wasGrounded: true,
                hasPieceHit: true,
                pieceHitY: 41.55f,
                hasTerrainGround: true,
                terrainGroundY: 40.0f,
                dt: 0.05f,
                out bool ledgeGrounded,
                out float ledgeSurface);

            Assert.True(ledgeGrounded);
            Assert.Equal(40.0f, ledgeSurface, 2);
            Assert.Equal(40.0f, tallLedgeY, 2);
        }

        [Fact]
        public void ComputeSmoothedVerticalSnap_GluesViaductRunners_AndReleasesOverDroppedDrawbridgeChasm()
        {
            // Viaduct deck at Y=45.0m above Y=20.0m seabed: runner descending onto plank snaps cleanly without clipping
            float viaductY = DeathrunBotNavMath.ComputeSmoothedVerticalSnap(
                currentY: 44.88f,
                verticalVelocity: -4.2f,
                wasGrounded: false,
                hasPieceHit: true,
                pieceHitY: 45.0f,
                hasTerrainGround: true,
                terrainGroundY: 20.0f,
                dt: 0.016f,
                out bool onViaduct,
                out float viaductSurface);

            Assert.True(onViaduct);
            Assert.Equal(45.0f, viaductSurface, 2);
            Assert.Equal(45.0f, viaductY, 2);

            // Over dropped drawbridge chasm (no piece hit, seabed 25m below > 2.6m snap range): falls via gravity
            float chasmY = DeathrunBotNavMath.ComputeSmoothedVerticalSnap(
                currentY: 45.0f,
                verticalVelocity: -1.5f,
                wasGrounded: true,
                hasPieceHit: false,
                pieceHitY: 0f,
                hasTerrainGround: true,
                terrainGroundY: 20.0f,
                dt: 0.016f,
                out bool chasmGrounded,
                out _);

            Assert.False(chasmGrounded);
            Assert.Equal(45.0f, chasmY, 2);

            // Upward jump launch is not pulled back down onto deck
            float jumpY = DeathrunBotNavMath.ComputeSmoothedVerticalSnap(
                currentY: 45.05f,
                verticalVelocity: 6.5f,
                wasGrounded: false,
                hasPieceHit: true,
                pieceHitY: 45.0f,
                hasTerrainGround: false,
                terrainGroundY: 0f,
                dt: 0.016f,
                out bool jumpGrounded,
                out _);

            Assert.False(jumpGrounded);
            Assert.Equal(45.05f, jumpY, 2);
        }

        // 2. 3-Ray Whisker Obstacle Avoidance (ComputeWhiskerSteerDirection)
        [Fact]
        public void ComputeWhiskerSteerDirection_SteersCleanlyAroundCabinsBarricadesAndCoursePillars()
        {
            var north = new Vec3Data(0f, 0f, 1f);

            // Clear path -> unchanged
            Vec3Data clear = DeathrunBotNavMath.ComputeWhiskerSteerDirection(north, false, false, false);
            Assert.Equal(0f, clear.X, 3);
            Assert.Equal(0f, clear.Y, 3);
            Assert.Equal(1f, clear.Z, 3);

            // Forward + Right blocked -> steer LEFT (negative X)
            Vec3Data steerLeft = DeathrunBotNavMath.ComputeWhiskerSteerDirection(north, true, false, true);
            Assert.True(steerLeft.X < -0.5f, $"Expected left steer around right obstacle, got {steerLeft}");
            Assert.Equal(0f, steerLeft.Y, 3);
            Assert.InRange(AngleBetweenHorizontalDeg(north, steerLeft), 40f, 70f);

            // Forward + Left blocked -> steer RIGHT (positive X)
            Vec3Data steerRight = DeathrunBotNavMath.ComputeWhiskerSteerDirection(north, true, true, false);
            Assert.True(steerRight.X > 0.5f, $"Expected right steer around left obstacle, got {steerRight}");
            Assert.InRange(AngleBetweenHorizontalDeg(north, steerRight), 40f, 70f);

            // Forward pillar directly ahead, both sides clear -> uses clearance / tie-break cleanly
            Vec3Data pillarRight = DeathrunBotNavMath.ComputeWhiskerSteerDirection(
                north, true, false, false, 0.5f, 1.1f, 1.5f, tieBreakSign: -1);
            Assert.True(pillarRight.X > 0.4f, $"Expected steer toward wider right clearance, got {pillarRight}");

            // Single-side whisker graze -> gentle lateral nudge while continuing forward
            Vec3Data grazeLeft = DeathrunBotNavMath.ComputeWhiskerSteerDirection(north, false, true, false);
            Assert.True(grazeLeft.X > 0.25f && grazeLeft.Z > 0.7f, $"Expected gentle right nudge, got {grazeLeft}");

            // Narrow doorway (forward clear, both sides equally grazed) -> threads straight through
            Vec3Data doorway = DeathrunBotNavMath.ComputeWhiskerSteerDirection(
                north, false, true, true, 1.5f, 0.8f, 0.8f);
            Assert.True(doorway.Z > 0.98f, $"Expected doorway centering, got {doorway}");

            // Corner dead-end (all 3 blocked) -> sharp ~85 deg slide toward more open side
            Vec3Data cornerEscape = DeathrunBotNavMath.ComputeWhiskerSteerDirection(
                north, true, true, true, 0.3f, 1.1f, 0.4f);
            Assert.True(cornerEscape.X < -0.9f, $"Expected sharp left corner escape, got {cornerEscape}");
            Assert.InRange(AngleBetweenHorizontalDeg(north, cornerEscape), 75f, 95f);
        }

        // 3. Stuck-Unwedge Rotation (IsHorizontallyStuck & ComputeUnwedgeHeading)
        [Fact]
        public void StuckUnwedge_DetectsLessThan035mOver11s_AndSteers80To115Degrees()
        {
            var anchor = new Vec3Data(100f, 42f, -50f);

            // Below 1.1s window -> not stuck
            Assert.False(DeathrunBotNavMath.IsHorizontallyStuck(anchor, anchor, elapsedSec: 1.05f));

            // Moved 0.20m horizontally over 1.1s (even with vertical bob) -> stuck!
            Assert.True(DeathrunBotNavMath.IsHorizontallyStuck(
                anchor,
                new Vec3Data(100.20f, 43.0f, -50f),
                elapsedSec: 1.1f));

            // Moved 0.50m horizontally over 1.1s -> making progress, NOT stuck
            Assert.False(DeathrunBotNavMath.IsHorizontallyStuck(
                anchor,
                new Vec3Data(100.50f, 42f, -50f),
                elapsedSec: 1.1f));

            // Verify unwedge rotation angle is ALWAYS within [80 deg, 115 deg]
            var blocked = new Vec3Data(0f, 0f, 1f);
            for (int seed = 0; seed < 12; seed++)
            {
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    Vec3Data unwedge = DeathrunBotNavMath.ComputeUnwedgeHeading(blocked, attempt, seed);
                    Assert.Equal(0f, unwedge.Y, 4);
                    float len = (float)Math.Sqrt((unwedge.X * unwedge.X) + (unwedge.Z * unwedge.Z));
                    Assert.InRange(len, 0.99f, 1.01f);

                    float deg = AngleBetweenHorizontalDeg(blocked, unwedge);
                    Assert.InRange(deg, 79.9f, 115.1f);
                }
            }

            // Respects open whisker preference
            Vec3Data preferLeft = DeathrunBotNavMath.ComputeUnwedgeHeading(blocked, 0, 0, leftClear: true, rightClear: false);
            Vec3Data preferRight = DeathrunBotNavMath.ComputeUnwedgeHeading(blocked, 0, 1, leftClear: false, rightClear: true);
            Assert.True(preferLeft.X < 0f);
            Assert.True(preferRight.X > 0f);

            // Alternates sides across consecutive attempts when symmetric
            Vec3Data att0 = DeathrunBotNavMath.ComputeUnwedgeHeading(blocked, 0, 2, false, false);
            Vec3Data att1 = DeathrunBotNavMath.ComputeUnwedgeHeading(blocked, 1, 2, false, false);
            Assert.True(Math.Sign(att0.X) != Math.Sign(att1.X));
        }

        // 4. Shallow Water Recovery (ComputeWaterRecoverySteer)
        [Fact]
        public void ComputeWaterRecoverySteer_RecoversGroundedSiegeHearthGuards_AndPreservesOceanEliminationInOtherModes()
        {
            var hearth = new Vec3Data(120f, 44f, -80f);
            var wetGuard = new Vec3Data(100f, 28.4f, -80f);

            // OpenWorldSiege / OpenWorldRealVillage (OpenWorldHere) -> clamps to 29.6f and steers uphill (+X) to Hearth
            bool recoveredOpenWorld = DeathrunBotNavMath.ComputeWaterRecoverySteer(
                DeathrunGameMode.DraugrSiege,
                DeathrunPlacementKind.OpenWorldHere,
                isOpenWorldSiegeActive: true,
                wetGuard,
                hearth,
                out Vec3Data openWorldSteer,
                out float openWorldY);

            Assert.True(recoveredOpenWorld);
            Assert.Equal(29.6f, openWorldY, 2);
            Assert.True(openWorldSteer.X > 0.99f && Math.Abs(openWorldSteer.Z) < 0.01f);

            // GroundedLand Siege -> also recovers
            bool recoveredGrounded = DeathrunBotNavMath.ComputeWaterRecoverySteer(
                DeathrunGameMode.DraugrSiege,
                DeathrunPlacementKind.GroundedLand,
                isOpenWorldSiegeActive: false,
                new Vec3Data(120f, 29.2f, -60f),
                hearth,
                out Vec3Data groundedSteer,
                out float groundedY);

            Assert.True(recoveredGrounded);
            Assert.Equal(29.6f, groundedY, 2);
            Assert.True(groundedSteer.Z < -0.99f);

            // Dry guard (Y >= 29.8f) -> no water recovery needed
            Assert.False(DeathrunBotNavMath.ComputeWaterRecoverySteer(
                DeathrunGameMode.DraugrSiege,
                DeathrunPlacementKind.GroundedLand,
                isOpenWorldSiegeActive: false,
                new Vec3Data(100f, 29.85f, -80f),
                hearth,
                out _,
                out _));

            // SkyCourseFallback Siege -> disabled
            Assert.False(DeathrunBotNavMath.ComputeWaterRecoverySteer(
                DeathrunGameMode.DraugrSiege,
                DeathrunPlacementKind.SkyCourseFallback,
                isOpenWorldSiegeActive: false,
                wetGuard,
                hearth,
                out _,
                out _));

            // Gauntlet, Derby, Spleef, HotPotato -> NEVER enabled (ocean splash elimination stays intact!)
            Assert.False(DeathrunBotNavMath.ComputeWaterRecoverySteer(
                DeathrunGameMode.LokisGauntlet, DeathrunPlacementKind.CoastalFjordViaduct, false, wetGuard, hearth, out _, out _));
            Assert.False(DeathrunBotNavMath.ComputeWaterRecoverySteer(
                DeathrunGameMode.KnockbackDerby, DeathrunPlacementKind.CoastalBayColiseum, false, wetGuard, hearth, out _, out _));
            Assert.False(DeathrunBotNavMath.ComputeWaterRecoverySteer(
                DeathrunGameMode.RunicSpleef, DeathrunPlacementKind.CoastalBayColiseum, false, wetGuard, hearth, out _, out _));
            Assert.False(DeathrunBotNavMath.ComputeWaterRecoverySteer(
                DeathrunGameMode.HotPotato, DeathrunPlacementKind.CoastalBayColiseum, false, wetGuard, hearth, out _, out _));
        }

        // 5. Mono.Cecil Static Audit: VisEquipment Validation, Nav 3.0 Wiring, Zero Queue<T>, Zero "clap"
        [Fact]
        public void MonoCecilAudit_VisEquipmentValidatesViaObjectDB_Nav3Wired_ZeroQueue_ZeroClap()
        {
            var (modPath, managedDir) = HookCheckTests.LocateArtifacts();
            using var resolver = new StaticResolver(Path.GetDirectoryName(modPath)!, managedDir);
            using var modAsm = AssemblyDefinition.ReadAssembly(
                modPath,
                new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            // A. VikingVisualCloneFactory validates via ObjectDB::GetItemPrefab & preserves dummy ZNetView + fireEvents = false
            TypeDefinition? factoryType = modAsm.MainModule.GetType("ValheimDeathrun.Visuals.VikingVisualCloneFactory");
            Assert.NotNull(factoryType);

            MethodDefinition? resolveNameMethod = factoryType!.Methods.FirstOrDefault(m => m.Name == "ResolveSafeVisItemName");
            Assert.NotNull(resolveNameMethod);
            Assert.Contains(
                resolveNameMethod!.Body.Instructions,
                ins => ins.Operand is MethodReference mr &&
                       mr.DeclaringType.Name == "ObjectDB" &&
                       mr.Name == "GetItemPrefab" &&
                       mr.Parameters.Count == 1 &&
                       mr.Parameters[0].ParameterType.FullName == "System.String");

            MethodDefinition? resolveHashMethod = factoryType.Methods.FirstOrDefault(m => m.Name == "ResolveSafeVisItemHash");
            Assert.NotNull(resolveHashMethod);
            Assert.Contains(
                resolveHashMethod!.Body.Instructions,
                ins => ins.Operand is MethodReference mr &&
                       mr.DeclaringType.Name == "ObjectDB" &&
                       mr.Name == "GetItemPrefab" &&
                       mr.Parameters.Count == 1 &&
                       mr.Parameters[0].ParameterType.FullName == "System.Int32");

            Assert.Contains(factoryType.Methods, m => m.Name == "EnsureDummyZeroZdoNetView");

            MethodDefinition? createProxy = factoryType.Methods.FirstOrDefault(m => m.Name == "CreateProxy");
            Assert.NotNull(createProxy);
            Assert.Contains(
                createProxy!.Body.Instructions,
                ins => ins.Operand is MethodReference mr &&
                       mr.DeclaringType.Name == "Animator" &&
                       mr.Name == "set_fireEvents");

            // Proxy.ApplyEquipment validates hashes before calling VisEquipment.Set*
            TypeDefinition? proxyType = factoryType.NestedTypes.FirstOrDefault(t => t.Name == "VikingVisualProxy");
            Assert.NotNull(proxyType);
            MethodDefinition? applyEq = proxyType!.Methods.FirstOrDefault(m => m.Name == "ApplyEquipment");
            Assert.NotNull(applyEq);
            Assert.Contains(
                applyEq!.Body.Instructions,
                ins => ins.Operand is MethodReference mr && mr.Name == "ResolveSafeVisItemHash");
            Assert.Contains(
                applyEq.Body.Instructions,
                ins => ins.Operand is MethodReference mr && mr.Name == "ResolveSafeVisItemName");

            // B. DeathrunBotController wires all 4 DeathrunBotNavMath helpers + ZoneSystem.GetGroundHeight
            TypeDefinition? botCtrlType = modAsm.MainModule.GetType("ValheimDeathrun.Match.DeathrunBotController");
            Assert.NotNull(botCtrlType);
            var botCalledMethods = botCtrlType!.Methods
                .Where(m => m.HasBody)
                .SelectMany(m => m.Body.Instructions)
                .Select(ins => ins.Operand as MethodReference)
                .Where(mr => mr != null)
                .Select(mr => $"{mr!.DeclaringType.Name}::{mr.Name}")
                .ToHashSet(StringComparer.Ordinal);

            Assert.Contains("DeathrunBotNavMath::ComputeSmoothedVerticalSnap", botCalledMethods);
            Assert.Contains("DeathrunBotNavMath::ComputeWhiskerSteerDirection", botCalledMethods);
            Assert.Contains("DeathrunBotNavMath::ComputeUnwedgeHeading", botCalledMethods);
            Assert.Contains("DeathrunBotNavMath::ComputeWaterRecoverySteer", botCalledMethods);
            Assert.Contains("ZoneSystem::GetGroundHeight", botCalledMethods);

            // C. Zero System.Collections.Generic.Queue<T> & Zero "clap" emote across entire ValheimDeathrun.dll
            foreach (TypeDefinition t in CollectAllTypes(modAsm.MainModule))
            {
                foreach (FieldDefinition f in t.Fields)
                {
                    Assert.False(
                        f.FieldType.FullName.Contains("System.Collections.Generic.Queue`1", StringComparison.Ordinal),
                        $"Forbidden Queue<T> field in {t.FullName}.{f.Name}");
                }

                foreach (MethodDefinition m in t.Methods)
                {
                    if (!m.HasBody) continue;
                    foreach (VariableDefinition v in m.Body.Variables)
                    {
                        Assert.False(
                            v.VariableType.FullName.Contains("System.Collections.Generic.Queue`1", StringComparison.Ordinal),
                            $"Forbidden Queue<T> local in {t.FullName}.{m.Name}");
                    }

                    foreach (Instruction ins in m.Body.Instructions)
                    {
                        string? opText = ins.Operand?.ToString();
                        Assert.False(
                            opText != null && opText.Contains("System.Collections.Generic.Queue`1", StringComparison.Ordinal),
                            $"Forbidden Queue<T> instruction in {t.FullName}.{m.Name}: {opText}");

                        if (ins.OpCode == OpCodes.Ldstr && ins.Operand is string s)
                        {
                            Assert.False(
                                string.Equals(s, "clap", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(s, "emote_clap", StringComparison.OrdinalIgnoreCase),
                                $"Forbidden unverified 'clap' emote string in {t.FullName}.{m.Name}: '{s}'");
                        }
                    }
                }
            }
        }
    }
}
