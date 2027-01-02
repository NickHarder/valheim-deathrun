#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using ValheimDeathrun.Core;
using Xunit;

namespace ValheimDeathrun.Tests
{
    public class AiRealismAndLaneSpreadTests
    {
        [Fact]
        public void ComputeViaductLaneOffsetX_SpreadsSixRunnersAcrossDistinctSafeLanesOn4mAnd6mDecks()
        {
            var lanes4m = new List<float>();
            var lanes6m = new List<float>();

            for (int i = 0; i < 6; i++)
            {
                float x4 = DeathrunBotNavMath.ComputeViaductLaneOffsetX(i, 6, deckHalfWidthMeters: 2.0f);
                float x6 = DeathrunBotNavMath.ComputeViaductLaneOffsetX(i, 6, deckHalfWidthMeters: 3.0f);

                Assert.InRange(x4, -1.221f, 1.221f);
                Assert.InRange(x6, -1.701f, 1.701f);

                lanes4m.Add(x4);
                lanes6m.Add(x6);
            }

            // All 6 lanes must be distinct on both 4m viaducts and 6m decks
            Assert.Equal(6, lanes4m.Select(v => (float)Math.Round(v, 3)).Distinct().Count());
            Assert.Equal(6, lanes6m.Select(v => (float)Math.Round(v, 3)).Distinct().Count());

            // 4m viaduct stays well clear of +/-1.95m guardrails (<= +/-1.22m), while 6m deck expands past 1.22m up to +/-1.70m
            Assert.True(lanes4m.Max(v => Math.Abs(v)) <= 1.221f);
            Assert.True(lanes6m.Max(v => Math.Abs(v)) >= 1.50f && lanes6m.Max(v => Math.Abs(v)) <= 1.701f);

            // Very narrow deck still clamps safely to >= 0.40m half-span
            float narrow = DeathrunBotNavMath.ComputeViaductLaneOffsetX(5, 6, deckHalfWidthMeters: 0.9f);
            Assert.InRange(narrow, -0.401f, 0.401f);
        }

        [Fact]
        public void ComputePersonalSeparationAndOvertakeSteer_PushesOverlappingRunnersApart_AndGeneratesOvertakeSteer()
        {
            // 1. Two nearly overlapping runners at (0, 0) and (0.05, 0.15) both moving +Z separate to >= 1.25m
            float ax = 0.0f, az = 0.0f, avx = 0.0f, avz = 7.4f;
            float bx = 0.05f, bz = 0.15f, bvx = 0.0f, bvz = 7.4f;
            const float dt = 0.02f;
            const float speed = 7.4f;

            for (int step = 0; step < 30; step++)
            {
                var neighborsA = new[] { (bx, bz, bvx, bvz) };
                var neighborsB = new[] { (ax, az, avx, avz) };

                DeathrunBotNavMath.ComputePersonalSeparationAndOvertakeSteer(
                    ax, az, avx, avz, 0f, 1f, selfBotId: 100, neighborsA,
                    out float dirAx, out float dirAz, minSeparationMeters: 1.25f, overtakeConeMeters: 3.8f);
                DeathrunBotNavMath.ComputePersonalSeparationAndOvertakeSteer(
                    bx, bz, bvx, bvz, 0f, 1f, selfBotId: 101, neighborsB,
                    out float dirBx, out float dirBz, minSeparationMeters: 1.25f, overtakeConeMeters: 3.8f);

                avx = dirAx * speed;
                avz = dirAz * speed;
                bvx = dirBx * speed;
                bvz = dirBz * speed;

                ax += avx * dt;
                az += avz * dt;
                bx += bvx * dt;
                bz += bvz * dt;
            }

            float finalDist = (float)Math.Sqrt(((ax - bx) * (ax - bx)) + ((az - bz) * (az - bz)));
            Assert.True(finalDist >= 1.25f, $"Expected overlapping runners to separate >= 1.25m, got {finalDist:0.00}m.");

            // Exact overlap breaks symmetrically using selfBotId tie-break
            DeathrunBotNavMath.ComputePersonalSeparationAndOvertakeSteer(
                0f, 0f, 0f, 7.4f, 0f, 1f, selfBotId: 100, new[] { (0f, 0f, 0f, 7.4f) },
                out float tieAx, out float tieAz);
            DeathrunBotNavMath.ComputePersonalSeparationAndOvertakeSteer(
                0f, 0f, 0f, 7.4f, 0f, 1f, selfBotId: 101, new[] { (0f, 0f, 0f, 7.4f) },
                out float tieBx, out float tieBz);
            Assert.True(Math.Sign(tieAx) != Math.Sign(tieBx), $"Expected opposite tie-break signs, got {tieAx:0.00} and {tieBx:0.00}.");

            // 2. Predictive overtaking steer when a slower runner lies 2.1m directly ahead
            var slowAhead = new[] { (0.10f, 2.10f, 0.0f, 2.5f) };
            DeathrunBotNavMath.ComputePersonalSeparationAndOvertakeSteer(
                0f, 0f, 0f, 7.4f, 0f, 1f, selfBotId: 102, slowAhead,
                out float overX, out float overZ, minSeparationMeters: 1.25f, overtakeConeMeters: 3.8f);

            Assert.True(Math.Abs(overX) >= 0.35f, $"Expected strong lateral overtake steer around slower runner, got ({overX:0.00}, {overZ:0.00}).");
            Assert.True(overZ > 0f, $"Expected forward progress while overtaking, got Z={overZ:0.00}.");
            float overLen = (float)Math.Sqrt((overX * overX) + (overZ * overZ));
            Assert.InRange(overLen, 0.99f, 1.01f);
        }

        [Fact]
        public void DerbyBotBrain_RivalOccupancyPenalties_SpreadSpleefAndHotPotatoBotsOntoDistinctTiles()
        {
            var brain = new DerbyBotBrain(randomSeed: 777);

            // 1. Runic Spleef: 4 bots near center (5,5) spread onto distinct tiles instead of stacking on (5,5)
            var spleefGrid = new DerbyGridSimulation(layoutKind: DerbyGridLayoutKind.Standard, randomSeed: 778);
            var decayMap = new float[11, 11];
            var spleefTargets = new List<(int Row, int Col)>();
            var spleefRivals = new List<DerbyRivalSample>();

            (int StartR, int StartC)[] spleefStarts = { (5, 4), (5, 6), (4, 5), (6, 5) };
            for (int i = 0; i < 4; i++)
            {
                SpleefBotDecision dec = brain.DecideRunicSpleefWithClutchRoll(
                    spleefGrid,
                    botTier: 0,
                    botRow: spleefStarts[i].StartR,
                    botCol: spleefStarts[i].StartC,
                    chiselReady: false,
                    basaltAvailable: false,
                    decayRemainingMap: decayMap,
                    rivals: spleefRivals,
                    clutchRoll01: 0.99,
                    botPersonalitySeed: 200 + i);

                spleefTargets.Add((dec.TargetRow, dec.TargetCol));
                // Register chosen tile as occupied by this bot when subsequent bots evaluate
                DerbyGridCell chosenCell = spleefGrid.GetCell(0, dec.TargetRow, dec.TargetCol);
                spleefRivals.Add(new DerbyRivalSample
                {
                    Tier = 0,
                    Row = dec.TargetRow,
                    Col = dec.TargetCol,
                    X = chosenCell.WorldX,
                    Z = chosenCell.WorldZ
                });
            }

            Assert.Equal(4, spleefTargets.Distinct().Count());

            // 2. Knockback Derby: rivals crowding (5,5) steer bot away from dogpiling center
            var derbyGrid = new DerbyGridSimulation(layoutKind: DerbyGridLayoutKind.Standard, randomSeed: 779);
            var derbyRivals = new[]
            {
                new DerbyRivalSample { Tier = 0, Row = 5, Col = 5, X = 0f, Z = 0f },
                new DerbyRivalSample { Tier = 0, Row = 5, Col = 6, X = 3f, Z = 0f }
            };
            DerbyBotDecision derbyDec = brain.DecideWithClutchRoll(
                derbyGrid,
                botTier: 0,
                botRow: 5,
                botCol: 4,
                botX: -3f,
                botZ: 0f,
                botBlastRange: 2,
                canDropBomb: false,
                basaltAvailable: false,
                activeBombs: Array.Empty<DerbyActiveBombSample>(),
                powerups: Array.Empty<DerbyPowerupSample>(),
                rivals: derbyRivals,
                clutchRoll01: 0.99,
                botPersonalitySeed: 205);
            Assert.False(derbyDec.TargetRow == 5 && derbyDec.TargetCol == 5,
                "Derby bot should not dogpile rival-occupied center tile (5,5).");

            // 3. Hot Potato: 4 clean runners fleeing a central holder scatter onto distinct tiles instead of stacking
            var hpGrid = new DerbyGridSimulation(layoutKind: DerbyGridLayoutKind.Standard, randomSeed: 780);
            var hpTargets = new List<(int Row, int Col)>();
            var hpParticipants = new List<HotPotatoRivalSample>
            {
                new HotPotatoRivalSample { PeerId = "holder_center", Tier = 0, Row = 5, Col = 5, X = 0f, Z = 0f, IsHolder = true }
            };

            (int StartR, int StartC)[] hpStarts = { (4, 4), (4, 6), (6, 4), (6, 6) };
            for (int i = 0; i < 4; i++)
            {
                DerbyGridCell startCell = hpGrid.GetCell(0, hpStarts[i].StartR, hpStarts[i].StartC);
                HotPotatoBotDecision dec = brain.DecideHotPotato(
                    hpGrid,
                    botTier: 0,
                    botRow: hpStarts[i].StartR,
                    botCol: hpStarts[i].StartC,
                    botX: startCell.WorldX,
                    botZ: startCell.WorldZ,
                    isHolder: false,
                    lastPasserPeerId: string.Empty,
                    passBackImmunitySec: 0f,
                    smokeJukeAvailable: false,
                    participants: hpParticipants,
                    botPersonalitySeed: 210 + i);

                hpTargets.Add((dec.TargetRow, dec.TargetCol));
                DerbyGridCell chosenCell = hpGrid.GetCell(0, dec.TargetRow, dec.TargetCol);
                hpParticipants.Add(new HotPotatoRivalSample
                {
                    PeerId = "runner_" + i,
                    Tier = 0,
                    Row = dec.TargetRow,
                    Col = dec.TargetCol,
                    X = chosenCell.WorldX,
                    Z = chosenCell.WorldZ,
                    IsHolder = false
                });
            }

            Assert.Equal(4, hpTargets.Distinct().Count());

            // 4. Multi-holder pincer: second holder avoids approaching along first holder's exact vector
            var multiHolderParticipants = new[]
            {
                new HotPotatoRivalSample { PeerId = "prey_1", Tier = 0, Row = 5, Col = 7, X = 6f, Z = 0f, IsHolder = false },
                new HotPotatoRivalSample { PeerId = "holder_1", Tier = 0, Row = 5, Col = 5, X = 0f, Z = 0f, IsHolder = true }
            };
            HotPotatoBotDecision holder2Dec = brain.DecideHotPotato(
                hpGrid,
                botTier: 0,
                botRow: 5,
                botCol: 4,
                botX: -3f,
                botZ: 0f,
                isHolder: true,
                lastPasserPeerId: string.Empty,
                passBackImmunitySec: 0f,
                smokeJukeAvailable: false,
                participants: multiHolderParticipants,
                botPersonalitySeed: 222);

            Assert.False(holder2Dec.TargetRow == 5 && holder2Dec.TargetCol == 5,
                "Second holder should flank/pincer instead of stepping directly onto first holder's tile (5,5).");
        }

        [Fact]
        public void ComputeBotAnimDesyncProfile_ProducesDistinctCycleOffsetsAndCadencesAcross12Bots()
        {
            var cycleOffsets = new HashSet<float>();
            var cadences = new HashSet<float>();

            for (int i = 0; i < 12; i++)
            {
                int botId = 100 + i;
                DeathrunBotNavMath.ComputeBotAnimDesyncProfile(
                    botId,
                    out float cycleOffset01,
                    out float strideCadence,
                    out float actionJitterSec,
                    out float repairCadenceSec);

                Assert.InRange(cycleOffset01, 0f, 0.99999f);
                Assert.InRange(strideCadence, 0.94f, 1.06f);
                Assert.InRange(actionJitterSec, 0.48f, 0.66f);
                Assert.InRange(repairCadenceSec, 0.56f, 0.76f);

                // Deterministic across repeated calls
                DeathrunBotNavMath.ComputeBotAnimDesyncProfile(
                    botId,
                    out float cycleOffset2,
                    out float strideCadence2,
                    out float actionJitter2,
                    out float repairCadence2);
                Assert.Equal(cycleOffset01, cycleOffset2);
                Assert.Equal(strideCadence, strideCadence2);
                Assert.Equal(actionJitterSec, actionJitter2);
                Assert.Equal(repairCadenceSec, repairCadence2);

                cycleOffsets.Add((float)Math.Round(cycleOffset01, 4));
                cadences.Add((float)Math.Round(strideCadence, 4));
            }

            Assert.Equal(12, cycleOffsets.Count);
            Assert.Equal(12, cadences.Count);
        }
    }
}
