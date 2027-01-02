using System;
using System.Collections.Generic;

namespace ValheimDeathrun.Core
{
    /// <summary>
    /// Smoothed kinematic sample for an active Runner evaluated by AI Loki.
    /// Pure C# (zero UnityEngine/BepInEx references).
    /// </summary>
    public sealed class RunnerKinematicSample
    {
        public string Id { get; set; } = string.Empty;
        public float PosX { get; set; }
        public float PosY { get; set; }
        public float PosZ { get; set; }
        public float VelX { get; set; }
        public float VelY { get; set; }
        public float VelZ { get; set; }
        public float PrevSpeed { get; set; }
        public float CurrentSpeed { get; set; }
        public bool IsAlive { get; set; } = true;
    }

    /// <summary>
    /// Candidate trap station evaluated by LokiTrapPredictor.
    /// </summary>
    public sealed class TrapHazardCandidate
    {
        public string TrapId { get; set; } = string.Empty;
        public float CenterX { get; set; }
        public float CenterY { get; set; }
        public float CenterZ { get; set; }
        public float Radius { get; set; } = 4.5f;
        public float TelegraphSec { get; set; } = 0.5f;
        public bool IsSingleUse { get; set; }
        public bool CanTrigger { get; set; } = true;
    }

    /// <summary>
    /// Tactical trigger output returned by LokiTrapPredictor.
    /// </summary>
    public sealed class LokiTriggerDecision
    {
        public bool ShouldTrigger { get; set; }
        public string TrapId { get; set; } = string.Empty;
        public int PredictedHits { get; set; }
        public bool HeldForAntiBait { get; set; }
        public bool HeldForCluster { get; set; }
    }

    /// <summary>
    /// Pure-C# AI 2.0 Loki TrapBot tactical predictor:
    /// 1. Velocity-leading interception: leadSec = reactionDelaySec + telegraphSec * 0.85f.
    /// 2. Anti-bait deceleration detection (speedDrop >= 3.2 m/s near hazard edge -> 0.6..1.1s hold).
    /// 3. Single-use cluster conservation (>= 3 alive runners and >= 2 within 18m -> wait up to 1.8s
    ///    unless the lone runner is about to exit the hazard zone untouched).
    /// Never allocates Queue&lt;T&gt;.
    /// </summary>
    public sealed class LokiTrapPredictor
    {
        public const float TelegraphLeadWeight = 0.85f;
        public const float AntiBaitSpeedDropThreshold = 3.2f;
        public const float AntiBaitReaccelSpeed = 4.0f;
        public const float AntiBaitHoldMinSec = 0.6f;
        public const float AntiBaitHoldMaxSec = 1.1f;
        public const float DefaultAntiBaitHoldChance = 0.15f;
        public const float ClusterMinAliveRunners = 3;
        public const float ClusterRangeMeters = 18.0f;
        public const float ClusterMaxWaitSec = 1.8f;

        private readonly Dictionary<string, float> _antiBaitHoldUntilSec =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _clusterWaitStartedSec =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly Random _rng;

        public float AntiBaitHoldChance { get; set; }

        public LokiTrapPredictor(float antiBaitHoldChance = DefaultAntiBaitHoldChance, int randomSeed = 4242)
        {
            AntiBaitHoldChance = Clamp01(antiBaitHoldChance);
            _rng = new Random(randomSeed);
        }

        public void Reset()
        {
            _antiBaitHoldUntilSec.Clear();
            _clusterWaitStartedSec.Clear();
        }

        public static float ComputeLeadSeconds(float reactionDelaySec, float telegraphSec)
        {
            float safeReaction = !IsFinite(reactionDelaySec) || reactionDelaySec < 0f ? 0f : reactionDelaySec;
            float safeTelegraph = !IsFinite(telegraphSec) || telegraphSec < 0f ? 0f : telegraphSec;
            return safeReaction + (safeTelegraph * TelegraphLeadWeight);
        }

        public static Vec3Data PredictPosition(RunnerKinematicSample runner, float reactionDelaySec, float telegraphSec)
        {
            if (runner == null ||
                !IsFinite(runner.PosX) || !IsFinite(runner.PosY) || !IsFinite(runner.PosZ))
            {
                return Vec3Data.Zero;
            }

            float vx = IsFinite(runner.VelX) ? runner.VelX : 0f;
            float vy = IsFinite(runner.VelY) ? runner.VelY : 0f;
            float vz = IsFinite(runner.VelZ) ? runner.VelZ : 0f;
            float leadSec = ComputeLeadSeconds(reactionDelaySec, telegraphSec);
            return new Vec3Data(
                runner.PosX + (vx * leadSec),
                runner.PosY + (vy * leadSec),
                runner.PosZ + (vz * leadSec));
        }

        public static bool IsPointInsideHazard(Vec3Data point, TrapHazardCandidate trap)
        {
            if (trap == null || !IsFinite(trap.Radius) || trap.Radius <= 0f || !point.IsFinite() ||
                !IsFinite(trap.CenterX) || !IsFinite(trap.CenterY) || !IsFinite(trap.CenterZ))
            {
                return false;
            }

            float dx = point.X - trap.CenterX;
            float dz = point.Z - trap.CenterZ;
            float dy = Math.Abs(point.Y - trap.CenterY);
            float verticalTolerance = Math.Max(4.5f, trap.Radius);
            return ((dx * dx) + (dz * dz)) <= (trap.Radius * trap.Radius) && dy <= verticalTolerance;
        }

        public static bool IsBaitDecelerating(RunnerKinematicSample runner, TrapHazardCandidate trap)
        {
            if (runner == null || !runner.IsAlive || trap == null || !IsFinite(trap.Radius) || trap.Radius <= 0f ||
                !IsFinite(runner.PosX) || !IsFinite(runner.PosZ) ||
                !IsFinite(runner.PrevSpeed) || !IsFinite(runner.CurrentSpeed))
            {
                return false;
            }

            float speedDrop = runner.PrevSpeed - runner.CurrentSpeed;
            if (speedDrop < AntiBaitSpeedDropThreshold)
            {
                return false;
            }

            if (runner.CurrentSpeed >= AntiBaitReaccelSpeed)
            {
                return false;
            }

            float distXz = DistanceXz(runner.PosX, runner.PosZ, trap.CenterX, trap.CenterZ);
            float minEdge = Math.Max(0f, trap.Radius * 0.75f);
            float maxEdge = trap.Radius + 4.5f;
            return distXz >= minEdge && distXz <= maxEdge;
        }

        public static bool IsRunnerAboutToExitUntouched(
            RunnerKinematicSample runner,
            TrapHazardCandidate trap,
            float reactionDelaySec)
        {
            if (runner == null || !runner.IsAlive || trap == null || !IsFinite(trap.Radius) || trap.Radius <= 0f ||
                !IsFinite(runner.PosX) || !IsFinite(runner.PosZ) ||
                !IsFinite(runner.VelX) || !IsFinite(runner.VelZ))
            {
                return false;
            }

            float offsetX = runner.PosX - trap.CenterX;
            float offsetZ = runner.PosZ - trap.CenterZ;
            float distSq = (offsetX * offsetX) + (offsetZ * offsetZ);
            float dotOutward = (offsetX * runner.VelX) + (offsetZ * runner.VelZ);

            // Moving away from trap center while already past the midpoint of the hazard
            if (dotOutward > 0.1f && distSq >= (trap.Radius * trap.Radius * 0.30f))
            {
                return true;
            }

            // Or after a short extra wait (0.35s) the predicted point would already leave the hazard
            Vec3Data delayedPos = PredictPosition(runner, reactionDelaySec + 0.35f, trap.TelegraphSec);
            return !IsPointInsideHazard(delayedPos, trap);
        }

        /// <summary>
        /// Selects the optimal ready trap pedestal along Loki's viaduct for AI Loki to walk to
        /// while staging for the leading runner. Prefers the first upcoming ready trap ahead of
        /// (or currently enclosing) <paramref name="leadingRunnerZ"/>, falling back to the nearest
        /// ready trap behind if the runner has already passed all ready stations.
        /// </summary>
        public static int SelectStagingTrapIndex(IReadOnlyList<TrapHazardCandidate> traps, float leadingRunnerZ)
        {
            if (traps == null || traps.Count == 0 || !IsFinite(leadingRunnerZ))
            {
                return -1;
            }

            int bestUpcomingIdx = -1;
            float bestUpcomingZ = float.MaxValue;
            int bestFallbackIdx = -1;
            float bestFallbackDist = float.MaxValue;

            for (int i = 0; i < traps.Count; i++)
            {
                TrapHazardCandidate trap = traps[i];
                if (trap == null || !trap.CanTrigger || !IsFinite(trap.CenterZ))
                {
                    continue;
                }

                float radius = IsFinite(trap.Radius) && trap.Radius > 0f ? trap.Radius : 0f;
                if (trap.CenterZ >= (leadingRunnerZ - radius))
                {
                    if (trap.CenterZ < bestUpcomingZ)
                    {
                        bestUpcomingZ = trap.CenterZ;
                        bestUpcomingIdx = i;
                    }
                }
                else
                {
                    float dist = Math.Abs(trap.CenterZ - leadingRunnerZ);
                    if (dist < bestFallbackDist)
                    {
                        bestFallbackDist = dist;
                        bestFallbackIdx = i;
                    }
                }
            }

            return bestUpcomingIdx >= 0 ? bestUpcomingIdx : bestFallbackIdx;
        }

        public LokiTriggerDecision Evaluate(
            IReadOnlyList<TrapHazardCandidate> traps,
            IReadOnlyList<RunnerKinematicSample> runners,
            float reactionDelaySec,
            float nowSec)
        {
            var bestTrigger = new LokiTriggerDecision();
            LokiTriggerDecision firstHeld = null;

            if (traps == null || traps.Count == 0 || runners == null || runners.Count == 0)
            {
                return bestTrigger;
            }

            for (int i = 0; i < traps.Count; i++)
            {
                LokiTriggerDecision candidate = EvaluateTrap(traps[i], runners, reactionDelaySec, nowSec);
                if (candidate.ShouldTrigger)
                {
                    if (!bestTrigger.ShouldTrigger || candidate.PredictedHits > bestTrigger.PredictedHits)
                    {
                        bestTrigger = candidate;
                    }
                }
                else if (firstHeld == null && (candidate.HeldForAntiBait || candidate.HeldForCluster))
                {
                    firstHeld = candidate;
                }
            }

            return bestTrigger.ShouldTrigger ? bestTrigger : (firstHeld ?? bestTrigger);
        }

        public LokiTriggerDecision EvaluateTrap(
            TrapHazardCandidate trap,
            IReadOnlyList<RunnerKinematicSample> runners,
            float reactionDelaySec,
            float nowSec)
        {
            var decision = new LokiTriggerDecision
            {
                TrapId = trap != null ? (trap.TrapId ?? string.Empty) : string.Empty
            };

            if (trap == null || !trap.CanTrigger || string.IsNullOrWhiteSpace(trap.TrapId) || trap.Radius <= 0f ||
                runners == null || runners.Count == 0)
            {
                return decision;
            }

            string trapKey = trap.TrapId.Trim();
            int aliveCount = 0;
            int predictedHits = 0;
            bool anyBaitDecelerating = false;
            bool anyReacceleratedIntoZone = false;
            RunnerKinematicSample lonePredictedRunner = null;

            for (int i = 0; i < runners.Count; i++)
            {
                RunnerKinematicSample r = runners[i];
                if (r == null || !r.IsAlive)
                {
                    continue;
                }

                aliveCount++;
                bool baiting = IsBaitDecelerating(r, trap);
                if (baiting)
                {
                    anyBaitDecelerating = true;
                }

                Vec3Data predicted = PredictPosition(r, reactionDelaySec, trap.TelegraphSec);
                if (IsPointInsideHazard(predicted, trap))
                {
                    predictedHits++;
                    lonePredictedRunner = r;
                    if (!baiting && r.CurrentSpeed >= AntiBaitReaccelSpeed)
                    {
                        anyReacceleratedIntoZone = true;
                    }
                }
            }

            decision.PredictedHits = predictedHits;

            // Active anti-bait hold check
            if (_antiBaitHoldUntilSec.TryGetValue(trapKey, out float holdUntil))
            {
                if (nowSec < holdUntil && !anyReacceleratedIntoZone)
                {
                    decision.HeldForAntiBait = true;
                    return decision;
                }

                _antiBaitHoldUntilSec.Remove(trapKey);
            }

            // Trigger a fresh anti-bait hold when a runner slams brakes at the hazard edge
            if (anyBaitDecelerating && !anyReacceleratedIntoZone && (predictedHits > 0 || aliveCount > 0))
            {
                bool shouldHold = AntiBaitHoldChance >= 1.0f ||
                                  (AntiBaitHoldChance > 0f && _rng.NextDouble() < AntiBaitHoldChance);
                if (shouldHold)
                {
                    float holdDuration = AntiBaitHoldMinSec +
                        ((float)_rng.NextDouble() * (AntiBaitHoldMaxSec - AntiBaitHoldMinSec));
                    _antiBaitHoldUntilSec[trapKey] = nowSec + holdDuration;
                    decision.HeldForAntiBait = true;
                    return decision;
                }
            }

            if (predictedHits <= 0)
            {
                _clusterWaitStartedSec.Remove(trapKey);
                return decision;
            }

            // Single-use cluster conservation when >= 3 runners are alive and >= 2 are within 18m
            if (trap.IsSingleUse && predictedHits == 1 && aliveCount >= ClusterMinAliveRunners && lonePredictedRunner != null)
            {
                int nearbyWithinClusterRange = CountAliveWithinRange(
                    runners,
                    lonePredictedRunner.PosX,
                    lonePredictedRunner.PosZ,
                    ClusterRangeMeters);

                if (nearbyWithinClusterRange >= 2)
                {
                    bool aboutToExit = IsRunnerAboutToExitUntouched(lonePredictedRunner, trap, reactionDelaySec);
                    if (!aboutToExit)
                    {
                        if (!_clusterWaitStartedSec.TryGetValue(trapKey, out float waitStart))
                        {
                            _clusterWaitStartedSec[trapKey] = nowSec;
                            waitStart = nowSec;
                        }

                        if ((nowSec - waitStart) < ClusterMaxWaitSec)
                        {
                            decision.HeldForCluster = true;
                            return decision;
                        }
                    }
                }
            }

            _clusterWaitStartedSec.Remove(trapKey);
            decision.ShouldTrigger = true;
            return decision;
        }

        private static int CountAliveWithinRange(
            IReadOnlyList<RunnerKinematicSample> runners,
            float refX,
            float refZ,
            float maxRange)
        {
            float maxRangeSq = maxRange * maxRange;
            int count = 0;
            for (int i = 0; i < runners.Count; i++)
            {
                RunnerKinematicSample r = runners[i];
                if (r == null || !r.IsAlive)
                {
                    continue;
                }

                float dx = r.PosX - refX;
                float dz = r.PosZ - refZ;
                if (((dx * dx) + (dz * dz)) <= maxRangeSq)
                {
                    count++;
                }
            }

            return count;
        }

        private static float DistanceXz(float x1, float z1, float x2, float z2)
        {
            float dx = x1 - x2;
            float dz = z1 - z2;
            return (float)Math.Sqrt((dx * dx) + (dz * dz));
        }

        private static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        private static float Clamp01(float v)
        {
            if (!IsFinite(v) || v < 0f) return 0f;
            return v > 1f ? 1f : v;
        }
    }
}
