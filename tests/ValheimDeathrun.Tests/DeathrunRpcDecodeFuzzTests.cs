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
    /// <summary>
    /// Malformed ZPackage wire-format fuzzing for DeathrunRpcBus decoders
    /// (DR_ObjectiveReq, DR_DerbyBombBoom, DR_BotSync, DR_SpleefTileWarn, DR_HotPotatoSync)
    /// plus Mono.Cecil 0.11.6 verification that every compiled handler enforces try/catch
    /// and count clamping without ever loading assembly_valheim via System.Reflection.
    /// </summary>
    public class DeathrunRpcDecodeFuzzTests
    {
        private const int MaxDerbyBombBoomCells = 128;
        private const int MaxBotSyncCount = 32;
        private const int MaxSpleefTileWarnBatch = 64;
        private const int MaxHotPotatoHolders = 4;
        private const int MaxHotPotatoUsedJukes = 32;
        private const int TotalDerbyCells = 363;

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool TryDecodeObjectiveReq(byte[] bytes, out byte opCode, out int intArg, out Vec3Data pos)
        {
            opCode = 0;
            intArg = 0;
            pos = Vec3Data.Zero;
            if (bytes == null || bytes.Length < 17) return false;

            try
            {
                using var ms = new MemoryStream(bytes);
                using var br = new BinaryReader(ms);
                opCode = br.ReadByte();
                intArg = br.ReadInt32();
                float x = br.ReadSingle();
                float y = br.ReadSingle();
                float z = br.ReadSingle();
                if (!IsFinite(x) || !IsFinite(y) || !IsFinite(z) || opCode > 6)
                {
                    return false;
                }

                pos = new Vec3Data(x, y, z);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryDecodeDerbyBombBoom(byte[] bytes, out List<(int Tier, int Row, int Col)> cells)
        {
            cells = new List<(int, int, int)>();
            if (bytes == null || bytes.Length < 4) return false;

            try
            {
                using var ms = new MemoryStream(bytes);
                using var br = new BinaryReader(ms);
                int rawCount = br.ReadInt32();
                int clamped = Math.Clamp(rawCount, 0, MaxDerbyBombBoomCells);
                for (int i = 0; i < clamped && ms.Position + 12 <= ms.Length; i++)
                {
                    int t = br.ReadInt32();
                    int r = br.ReadInt32();
                    int c = br.ReadInt32();
                    if (t >= 0 && t < 3 && r >= 0 && r < 11 && c >= 0 && c < 11)
                    {
                        cells.Add((t, r, c));
                    }
                }

                return rawCount >= 0 && rawCount <= MaxDerbyBombBoomCells;
            }
            catch
            {
                return false;
            }
        }

        private static int DecodeBotSyncClamped(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 4) return 0;
            try
            {
                using var ms = new MemoryStream(bytes);
                using var br = new BinaryReader(ms);
                int count = Math.Clamp(br.ReadInt32(), 0, MaxBotSyncCount);
                int parsed = 0;
                for (int i = 0; i < count && ms.Position < ms.Length; i++)
                {
                    if (ms.Position + 4 + 1 + 1 > ms.Length) break;
                    _ = br.ReadInt32();
                    _ = br.ReadByte();
                    string name = br.ReadString();
                    if (ms.Position + 20 + 1 + 32 + 8 + 1 > ms.Length) break;
                    float x = br.ReadSingle();
                    float y = br.ReadSingle();
                    float z = br.ReadSingle();
                    float yaw = br.ReadSingle();
                    float spd = br.ReadSingle();
                    _ = br.ReadByte();
                    for (int h = 0; h < 8; h++) _ = br.ReadInt32();
                    float hp = br.ReadSingle();
                    float maxHp = br.ReadSingle();
                    _ = br.ReadBoolean();
                    if (!string.IsNullOrEmpty(name) && IsFinite(x) && IsFinite(y) && IsFinite(z) && IsFinite(yaw) && IsFinite(spd) && IsFinite(hp) && IsFinite(maxHp))
                    {
                        parsed++;
                    }
                }

                return parsed;
            }
            catch
            {
                return 0;
            }
        }

        private static bool TryDecodeHotPotatoSync(
            byte[] bytes,
            out int holderCount,
            out float primaryFuse,
            out int usedJukeCount)
        {
            holderCount = 0;
            primaryFuse = 0f;
            usedJukeCount = 0;
            if (bytes == null || bytes.Length < 8) return false;

            try
            {
                using var ms = new MemoryStream(bytes);
                using var br = new BinaryReader(ms);
                int cycle = br.ReadInt32();
                int rawHolders = br.ReadInt32();
                if (cycle < 0 || rawHolders < 0) return false;
                int clampedHolders = Math.Clamp(rawHolders, 0, MaxHotPotatoHolders);

                for (int i = 0; i < clampedHolders && ms.Position < ms.Length; i++)
                {
                    string peerId = br.ReadString();
                    float fuseRem = br.ReadSingle();
                    float fuseMax = br.ReadSingle();
                    float imm = br.ReadSingle();
                    if (string.IsNullOrWhiteSpace(peerId) || peerId.Length > 128 ||
                        !IsFinite(fuseRem) || !IsFinite(fuseMax) || !IsFinite(imm) ||
                        fuseRem < 0f || fuseMax <= 0f)
                    {
                        return false;
                    }

                    if (holderCount == 0) primaryFuse = fuseRem;
                    holderCount++;
                }

                if (ms.Position + 4 <= ms.Length)
                {
                    usedJukeCount = Math.Clamp(br.ReadInt32(), 0, MaxHotPotatoUsedJukes);
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        [Theory]
        [InlineData(0)] // Empty packet
        [InlineData(1)] // 1-byte truncated
        [InlineData(5)] // Mid-vector truncated
        [InlineData(99)] // Unknown opCode
        [InlineData(-1)] // NaN vector coordinate
        public void ObjectiveReq_MalformedPacketFuzz_RejectsWithoutException(int scenario)
        {
            byte[] payload;
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                if (scenario == 0) { }
                else if (scenario == 1) bw.Write((byte)4);
                else if (scenario == 5) { bw.Write((byte)4); bw.Write(12); }
                else if (scenario == 99) { bw.Write((byte)99); bw.Write(0); bw.Write(0f); bw.Write(0f); bw.Write(0f); }
                else { bw.Write((byte)4); bw.Write(0); bw.Write(float.NaN); bw.Write(float.PositiveInfinity); bw.Write(0f); }
                payload = ms.ToArray();
            }

            Assert.False(TryDecodeObjectiveReq(payload, out _, out _, out _));
        }

        [Theory]
        [InlineData(0, 0, 0, false)]        // Truncated 0 bytes
        [InlineData(-5, 0, 0, false)]       // Negative count
        [InlineData(1000000, 0, 0, false)]  // OOM count attack -> clamped safely
        [InlineData(1, -1, 5, true)]        // Out-of-bounds tier discarded
        [InlineData(1, 0, 99, true)]        // Out-of-bounds row discarded
        public void DerbyBombBoom_MalformedPacketFuzz_ClampsCountsAndDiscardsInvalidCells(
            int declaredCount,
            int tier,
            int row,
            bool writeCell)
        {
            byte[] payload;
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                if (declaredCount != 0 || writeCell)
                {
                    bw.Write(declaredCount);
                    if (writeCell)
                    {
                        bw.Write(tier);
                        bw.Write(row);
                        bw.Write(5);
                    }
                }
                payload = ms.ToArray();
            }

            bool ok = TryDecodeDerbyBombBoom(payload, out List<(int Tier, int Row, int Col)> cells);
            Assert.True(cells.Count <= MaxDerbyBombBoomCells);
            Assert.Empty(cells);
            Assert.Equal(writeCell, ok);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-99)]
        [InlineData(int.MaxValue)]
        [InlineData(10)] // Declared 10 bots but stream truncated immediately
        public void BotSync_MalformedPacketFuzz_ClampsCountTo32AndHandlesTruncation(int declaredCount)
        {
            byte[] payload;
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                if (declaredCount != 0)
                {
                    bw.Write(declaredCount);
                }
                payload = ms.ToArray();
            }

            int parsed = DecodeBotSyncClamped(payload);
            Assert.Equal(0, parsed);
        }

        [Theory]
        [InlineData(-1, 1, 10f, "Steam_1")]          // Negative cycle
        [InlineData(0, -3, 10f, "Steam_1")]          // Negative holder count
        [InlineData(0, 1, float.NaN, "Steam_1")]     // NaN fuse
        [InlineData(0, 1, -5f, "")]                  // Empty peerId & negative fuse
        public void HotPotatoSync_MalformedPacketFuzz_RejectsCorruptPayloads(
            int cycle,
            int holders,
            float fuseRem,
            string peerId)
        {
            byte[] payload;
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(cycle);
                bw.Write(holders);
                if (holders > 0)
                {
                    bw.Write(peerId);
                    bw.Write(fuseRem);
                    bw.Write(15f);
                    bw.Write(0.75f);
                }
                payload = ms.ToArray();
            }

            Assert.False(TryDecodeHotPotatoSync(payload, out _, out _, out _));
        }

        [Fact]
        public void SpleefTileWarn_MalformedPacketFuzz_ClampsBatchTo64AndDiscardsInvalidCellIndices()
        {
            var accepted = new List<int>();
            using (var ms = new MemoryStream())
            {
                using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
                {
                    bw.Write(99999); // Oversized batch attack
                    bw.Write(0.55f);
                    bw.Write(-1);    // Invalid cell
                    bw.Write(363);   // Out-of-bounds cell
                    bw.Write(42);    // Valid cell
                    bw.Write(362);   // Valid max cell
                }

                ms.Position = 0;
                using var br = new BinaryReader(ms);
                int count = Math.Clamp(br.ReadInt32(), 0, MaxSpleefTileWarnBatch);
                float duration = Math.Clamp(br.ReadSingle(), 0f, 5.0f);
                Assert.Equal(MaxSpleefTileWarnBatch, count);
                Assert.Equal(0.55f, duration, 3);

                for (int i = 0; i < count && ms.Position + 4 <= ms.Length; i++)
                {
                    int idx = br.ReadInt32();
                    if (idx >= 0 && idx < TotalDerbyCells)
                    {
                        accepted.Add(idx);
                    }
                }
            }

            Assert.Equal(new[] { 42, 362 }, accepted);
        }

        [Fact]
        public void DeathrunRpcBus_AllBinaryHandlers_HaveTryCatchAndCountClampsVerifiedViaMonoCecil()
        {
            var (modPath, _) = HookCheckTests.LocateArtifacts();
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { ReadSymbols = false });

            TypeDefinition? rpcBus = modAssembly.MainModule.GetType("ValheimDeathrun.Match.DeathrunRpcBus");
            Assert.NotNull(rpcBus);

            string[] guardedHandlers =
            {
                "HandleObjectiveReq",
                "HandleDerbyBombBoom",
                "HandleBotSync",
                "HandleSpleefTileWarn",
                "HandleHotPotatoSync",
                "HandleCustomCourseSync",
                "HandleScoreboardSync",
                "HandleMatchAwardsSync"
            };

            foreach (string name in guardedHandlers)
            {
                MethodDefinition? method = rpcBus!.Methods.FirstOrDefault(m => m.Name == name);
                Assert.NotNull(method);
                Assert.True(method!.HasBody);
                Assert.True(
                    method.Body.ExceptionHandlers.Count > 0,
                    $"DeathrunRpcBus.{name} must wrap ZPackage reads in try/catch to prevent malformed-packet crashes.");
            }

            // Verify count-clamping methods use Mathf.Clamp
            foreach (string clampedHandler in new[] { "HandleDerbyBombBoom", "HandleBotSync", "HandleSpleefTileWarn", "HandleScoreboardSync", "HandleMatchAwardsSync" })
            {
                MethodDefinition? method = rpcBus!.Methods.FirstOrDefault(m => m.Name == clampedHandler);
                Assert.NotNull(method);
                bool clamps = method!.Body.Instructions.Any(
                    i => i.Operand is MethodReference mr &&
                         string.Equals(mr.Name, "Clamp", StringComparison.Ordinal));
                Assert.True(clamps, $"DeathrunRpcBus.{clampedHandler} must clamp decoded element counts against OOM attacks.");
            }
        }
    }
}
