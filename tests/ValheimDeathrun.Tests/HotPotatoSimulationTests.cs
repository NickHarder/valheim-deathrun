#nullable enable
using System;
using System.Collections.Generic;
using ValheimDeathrun.Core;
using Xunit;

namespace ValheimDeathrun.Tests
{
    public class HotPotatoSimulationTests
    {
        [Theory]
        [InlineData(0, 15.0f)]
        [InlineData(1, 13.5f)]
        [InlineData(2, 12.0f)]
        [InlineData(3, 10.5f)]
        [InlineData(4, 9.0f)]
        [InlineData(6, 7.0f)]
        public void ComputeFuseForCycle_ShrinksMonotonically_AndClampsAtFloor(int cycleIndex, float expectedFuseSec)
        {
            var sim = new HotPotatoSimulation(randomSeed: 7001);
            Assert.Equal(expectedFuseSec, sim.ComputeFuseForCycle(cycleIndex), 3);
        }

        [Fact]
        public void StartNextCycle_SelectsSingleHolderUnder7_AndDualHoldersAt7OrMore()
        {
            var sixPlayers = new[] { "p1", "p2", "p3", "p4", "p5", "p6" };
            var sim6 = new HotPotatoSimulation(randomSeed: 7002);
            Assert.True(sim6.StartNextCycle(sixPlayers));
            Assert.Single(sim6.ActiveHolders);

            var sevenPlayers = new[] { "p1", "p2", "p3", "p4", "p5", "p6", "p7" };
            var sim7 = new HotPotatoSimulation(randomSeed: 7003);
            Assert.True(sim7.StartNextCycle(sevenPlayers));
            Assert.Equal(2, sim7.ActiveHolders.Count);
            Assert.NotEqual(sim7.ActiveHolders[0].PeerId, sim7.ActiveHolders[1].PeerId);
        }

        [Fact]
        public void TryPassCore_Enforces075SecPassBackImmunity_AllowsThirdPartyPass_ThenAllowsPassBackAfterExpiry()
        {
            var alive = new[] { "A", "B", "C" };
            var sim = new HotPotatoSimulation(randomSeed: 7004);
            Assert.True(sim.StartNextCycle(alive));

            string holderA = sim.ActiveHolders[0].PeerId;
            string peerB = holderA == "A" ? "B" : "A";
            string peerC = holderA == "C" ? "B" : (peerB == "C" ? "A" : "C");

            var pos0 = new Vec3Data(0f, 5624f, 0f);
            var posNear = new Vec3Data(2.5f, 5624f, 0f);

            // A -> B succeeds and sets 0.75s pass-back immunity toward A
            Assert.True(sim.TryPassCore(holderA, peerB, pos0, posNear, alive, out HotPotatoPassEvent pass1));
            Assert.NotNull(pass1);
            Assert.True(sim.IsHolder(peerB));
            Assert.False(sim.IsHolder(holderA));

            // B -> A at t=+0.20s and t=+0.70s MUST be rejected
            sim.Tick(0.20f, alive);
            Assert.False(sim.TryPassCore(peerB, holderA, posNear, pos0, alive, out _));

            sim.Tick(0.50f, alive); // total 0.70s < 0.75s
            Assert.False(sim.TryPassCore(peerB, holderA, posNear, pos0, alive, out _));

            // Wait another 0.06s (0.76s >= 0.75s) -> pass-back B -> A now succeeds!
            sim.Tick(0.06f, alive);
            Assert.True(sim.TryPassCore(peerB, holderA, posNear, pos0, alive, out _));
            Assert.True(sim.IsHolder(holderA));

            // Immediately after receiving, holderA can pass to third-party C (not immune!)
            Assert.True(sim.TryPassCore(holderA, peerC, pos0, posNear, alive, out HotPotatoPassEvent pass3));
            Assert.Equal(peerC, pass3.ToPeerId);
            Assert.True(sim.IsHolder(peerC));
        }

        [Fact]
        public void TryPassCore_RejectsOutOfRange_SelfPass_DeadTarget_AndHolderToHolder()
        {
            var alive = new[] { "p1", "p2", "p3", "p4", "p5", "p6", "p7" };
            var sim = new HotPotatoSimulation(randomSeed: 7005);
            Assert.True(sim.StartNextCycle(alive));
            Assert.Equal(2, sim.ActiveHolders.Count);

            string h1 = sim.ActiveHolders[0].PeerId;
            string h2 = sim.ActiveHolders[1].PeerId;
            string clean = "p1";
            for (int i = 0; i < alive.Length; i++)
            {
                if (!sim.IsHolder(alive[i]))
                {
                    clean = alive[i];
                    break;
                }
            }

            var origin = new Vec3Data(0f, 5624f, 0f);
            var far = new Vec3Data(6.0f, 5624f, 0f); // > 4.2m
            var near = new Vec3Data(2.0f, 5624f, 0f);

            Assert.False(sim.TryPassCore(h1, clean, origin, far, alive, out _)); // Out of range
            Assert.False(sim.TryPassCore(h1, h1, origin, origin, alive, out _)); // Self pass
            Assert.False(sim.TryPassCore(h1, "dead_peer", origin, near, alive, out _)); // Dead target
            Assert.False(sim.TryPassCore(h1, h2, origin, near, alive, out _)); // Holder to holder
            Assert.False(sim.TryPassCore(clean, h1, origin, near, alive, out _)); // Non-holder passer
        }

        [Fact]
        public void TryPassCore_AppliesMinClutchFuseFloor_OnLatePass()
        {
            var alive = new[] { "p1", "p2" };
            var sim = new HotPotatoSimulation(randomSeed: 7006, initialFuseSec: 10f);
            sim.StartNextCycle(alive);
            string h = sim.ActiveHolders[0].PeerId;
            string other = h == "p1" ? "p2" : "p1";

            // Burn fuse down to 0.10s (< 0.35s clutch floor)
            sim.Tick(9.90f, alive);
            Assert.True(sim.TryGetHolderState(h, out HotPotatoHolderState st));
            Assert.True(st.FuseRemainingSec <= 0.15f);

            Assert.True(sim.TryPassCore(h, other, Vec3Data.Zero, new Vec3Data(1f, 0f, 0f), alive, out _));
            Assert.True(sim.TryGetHolderState(other, out HotPotatoHolderState nextSt));
            Assert.True(nextSt.FuseRemainingSec >= HotPotatoSimulation.MinClutchPassFuseFloorSec);
        }

        [Fact]
        public void SmokeJuke_CleanRunnerGetsOneChargePerCycle_HoldersDenied_ResetsOnNewCycle()
        {
            var alive = new List<string> { "p1", "p2", "p3" };
            var sim = new HotPotatoSimulation(randomSeed: 7007, initialFuseSec: 8f);
            sim.StartNextCycle(alive);

            string holder = sim.ActiveHolders[0].PeerId;
            string runner = holder == "p1" ? "p2" : "p1";

            Assert.False(sim.CanUseJuke(holder));
            Assert.False(sim.TryUseJuke(holder));

            Assert.True(sim.CanUseJuke(runner));
            Assert.True(sim.TryUseJuke(runner));
            Assert.False(sim.CanUseJuke(runner));
            Assert.False(sim.TryUseJuke(runner));
            Assert.Contains(runner, sim.CopyUsedJukePeerIds());

            // Let fuse expire -> starts cycle 1 -> Smoke Juke resets for remaining clean runners!
            HotPotatoTickResult end = sim.Tick(8.1f, alive);
            Assert.True(end.StartedNewCycle);
            Assert.Equal(1, sim.CycleIndex);
            alive.Remove(holder);
            string nextClean = sim.IsHolder(alive[0]) ? alive[1] : alive[0];
            Assert.True(sim.CanUseJuke(nextClean));
        }

        [Fact]
        public void Tick_EliminatesExpiredHolder_StartsNextCycle_AndCrownsLastStandingWinner()
        {
            var alive = new List<string> { "p1", "p2", "p3" };
            var sim = new HotPotatoSimulation(randomSeed: 7008, initialFuseSec: 12f, fuseShrinkPerCycleSec: 2f, fuseFloorSec: 7f);
            sim.StartNextCycle(alive);
            Assert.Equal(12f, sim.GetPrimaryFuseMax(), 2);

            // Cycle 0 explosion
            HotPotatoTickResult r1 = sim.Tick(12.1f, alive);
            Assert.Single(r1.EliminatedPeerIds);
            Assert.True(r1.StartedNewCycle);
            Assert.False(r1.RoundComplete);
            alive.Remove(r1.EliminatedPeerIds[0]);
            Assert.Equal(2, alive.Count);
            Assert.Equal(10f, sim.GetPrimaryFuseMax(), 2);

            // Cycle 1 explosion -> crowns sole survivor!
            HotPotatoTickResult r2 = sim.Tick(10.1f, alive);
            Assert.Single(r2.EliminatedPeerIds);
            Assert.True(r2.RoundComplete);
            Assert.True(sim.IsRoundComplete);
            alive.Remove(r2.EliminatedPeerIds[0]);
            Assert.Single(alive);
            Assert.Equal(alive[0], r2.WinnerPeerId);
            Assert.Equal(alive[0], sim.WinnerPeerId);
        }

        [Fact]
        public void HandleParticipantEliminatedExternally_ReassignsCoreWithGraceFloor_AndCrownsWhenOneLeft()
        {
            var alive = new List<string> { "p1", "p2", "p3", "p4", "p5", "p6", "p7" };
            var sim = new HotPotatoSimulation(randomSeed: 7009);
            sim.StartNextCycle(alive);
            Assert.Equal(2, sim.ActiveHolders.Count);

            // Burn fuse down to 1.0s, then drop holder[0] into the void
            sim.Tick(14.0f, alive);
            string fallenHolder = sim.ActiveHolders[0].PeerId;
            alive.Remove(fallenHolder);

            Assert.True(sim.HandleParticipantEliminatedExternally(fallenHolder, alive));
            Assert.False(sim.IsRoundComplete);
            Assert.Equal(2, sim.ActiveHolders.Count);
            // Reassigned second core must receive >= 5.0s safety grace floor
            Assert.Contains(sim.ActiveHolders, h => h.FuseRemainingSec >= 5.0f);

            // Drop everyone down to 1 survivor
            while (alive.Count > 1)
            {
                string victim = alive[0];
                alive.RemoveAt(0);
                sim.HandleParticipantEliminatedExternally(victim, alive);
            }

            Assert.True(sim.IsRoundComplete);
            Assert.Equal(alive[0], sim.WinnerPeerId);
        }

        [Theory]
        [InlineData(8001, 3)]
        [InlineData(8002, 4)]
        [InlineData(8003, 5)]
        [InlineData(8004, 7)]
        [InlineData(8005, 8)]
        [InlineData(8006, 10)]
        public void HotPotatoSimulation_FullMatchFuzz_AlwaysTerminatesWithValidLastStandingWinner(
            int seed,
            int playerCount)
        {
            var rng = new Random(seed);
            var alive = new List<string>(playerCount);
            for (int i = 0; i < playerCount; i++)
            {
                alive.Add("Steam_7656119800000" + i);
            }

            var sim = new HotPotatoSimulation(randomSeed: seed);
            Assert.True(sim.StartNextCycle(alive));

            int safetyTicks = 0;
            while (!sim.IsRoundComplete && safetyTicks < 5000)
            {
                safetyTicks++;

                // Attempt random valid pass occasionally
                if (sim.ActiveHolders.Count > 0 && rng.NextDouble() < 0.25)
                {
                    string holder = sim.ActiveHolders[rng.Next(0, sim.ActiveHolders.Count)].PeerId;
                    string candidate = alive[rng.Next(0, alive.Count)];
                    sim.TryPassCore(holder, candidate, Vec3Data.Zero, new Vec3Data(2.0f, 0f, 0f), alive, out _);
                }

                HotPotatoTickResult res = sim.Tick(0.25f, alive);
                foreach (string elim in res.EliminatedPeerIds)
                {
                    alive.RemoveAll(p => DeathrunPeerIdHelper.AreSamePeer(p, elim));
                }
            }

            Assert.True(sim.IsRoundComplete, $"HotPotato match with {playerCount} players did not terminate cleanly.");
            Assert.Single(alive);
            Assert.True(DeathrunPeerIdHelper.AreSamePeer(alive[0], sim.WinnerPeerId));
        }

        [Fact]
        public void HotPotatoSimulation_PeerIdNormalization_WorksWithSteamPrefixAndBareDigits()
        {
            var alive = new[] { "Steam_76561198000000111", "Steam_76561198000000222" };
            var sim = new HotPotatoSimulation(randomSeed: 7010);
            sim.StartNextCycle(alive);

            string holderNorm = sim.ActiveHolders[0].PeerId;
            string otherBare = holderNorm == "76561198000000111" ? "76561198000000222" : "76561198000000111";

            Assert.True(sim.IsHolder("Steam_" + holderNorm));
            Assert.True(sim.IsHolder(holderNorm));
            Assert.True(sim.TryPassCore("Steam_" + holderNorm, otherBare, Vec3Data.Zero, new Vec3Data(1f, 0f, 0f), alive, out _));
            Assert.True(sim.IsHolder("Steam_" + otherBare));
        }
    }
}
