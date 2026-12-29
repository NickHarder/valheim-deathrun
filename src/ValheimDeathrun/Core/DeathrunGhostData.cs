using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ValheimDeathrun.Core
{
    /// <summary>
    /// Single 10 Hz course-relative pose sample for PB Racing Ghost Wisp playback.
    /// Pure C# (zero UnityEngine/BepInEx references).
    /// </summary>
    public struct GhostSample
    {
        public float TimeSec;
        public float X;
        public float Y;
        public float Z;
        public float YawDeg;

        public GhostSample(float timeSec, float x, float y, float z, float yawDeg)
        {
            TimeSec = timeSec;
            X = x;
            Y = y;
            Z = z;
            YawDeg = yawDeg;
        }

        public bool IsFinite()
        {
            return !float.IsNaN(TimeSec) && !float.IsInfinity(TimeSec) &&
                   !float.IsNaN(X) && !float.IsInfinity(X) &&
                   !float.IsNaN(Y) && !float.IsInfinity(Y) &&
                   !float.IsNaN(Z) && !float.IsInfinity(Z) &&
                   !float.IsNaN(YawDeg) && !float.IsInfinity(YawDeg);
        }
    }

    /// <summary>
    /// Personal Best ghost recording persisted under BepInEx/config/ValheimDeathrun/Ghosts/&lt;CourseName&gt;.ghost.json.
    /// Sample count is strictly capped at 3000 (5 minutes at 10 Hz).
    /// </summary>
    public sealed class DeathrunGhostRecording
    {
        public const int CurrentSchemaVersion = 1;
        public const int DefaultSampleRateHz = 10;
        public const int MaxSampleCount = 3000;

        public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        public string CourseName { get; set; } = string.Empty;
        public string RunnerName { get; set; } = string.Empty;
        public float TotalTimeSec { get; set; }
        public int SampleRateHz { get; set; } = DefaultSampleRateHz;
        public List<float> CheckpointSplitSec { get; set; } = new List<float>();
        public List<GhostSample> Samples { get; set; } = new List<GhostSample>();

        public bool TryAddSample(GhostSample sample)
        {
            if (Samples == null)
            {
                Samples = new List<GhostSample>();
            }

            if (Samples.Count >= MaxSampleCount || !sample.IsFinite() || sample.TimeSec < 0f)
            {
                return false;
            }

            Samples.Add(sample);
            return true;
        }
    }

    /// <summary>
    /// Pure-C# serializer, pose interpolator, and checkpoint split delta calculator for PB Ghost Wisps.
    /// Never allocates Queue&lt;T&gt;.
    /// </summary>
    public static class DeathrunGhostData
    {
        public static string SerializeJson(DeathrunGhostRecording recording)
        {
            DeathrunGhostRecording rec = recording ?? new DeathrunGhostRecording();
            var sb = new StringBuilder(4096);
            sb.Append("{\n");
            sb.Append("  \"SchemaVersion\": ");
            sb.Append((rec.SchemaVersion <= 0 ? DeathrunGhostRecording.CurrentSchemaVersion : rec.SchemaVersion).ToString(CultureInfo.InvariantCulture));
            sb.Append(",\n");
            sb.Append("  \"CourseName\": ");
            DeathrunMiniJson.WriteEscapedString(sb, rec.CourseName ?? string.Empty);
            sb.Append(",\n");
            sb.Append("  \"RunnerName\": ");
            DeathrunMiniJson.WriteEscapedString(sb, rec.RunnerName ?? string.Empty);
            sb.Append(",\n");
            sb.Append("  \"TotalTimeSec\": ");
            sb.Append(FormatFloat(rec.TotalTimeSec));
            sb.Append(",\n");
            sb.Append("  \"SampleRateHz\": ");
            sb.Append((rec.SampleRateHz <= 0 ? DeathrunGhostRecording.DefaultSampleRateHz : rec.SampleRateHz).ToString(CultureInfo.InvariantCulture));
            sb.Append(",\n");

            sb.Append("  \"CheckpointSplitSec\": [");
            if (rec.CheckpointSplitSec != null && rec.CheckpointSplitSec.Count > 0)
            {
                for (int i = 0; i < rec.CheckpointSplitSec.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(FormatFloat(rec.CheckpointSplitSec[i]));
                }
            }
            sb.Append("],\n");

            sb.Append("  \"Samples\": [");
            int sampleCount = rec.Samples != null
                ? Math.Min(rec.Samples.Count, DeathrunGhostRecording.MaxSampleCount)
                : 0;
            if (sampleCount > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < sampleCount; i++)
                {
                    GhostSample s = rec.Samples[i];
                    sb.Append("    [");
                    sb.Append(FormatFloat(s.TimeSec));
                    sb.Append(", ");
                    sb.Append(FormatFloat(s.X));
                    sb.Append(", ");
                    sb.Append(FormatFloat(s.Y));
                    sb.Append(", ");
                    sb.Append(FormatFloat(s.Z));
                    sb.Append(", ");
                    sb.Append(FormatFloat(s.YawDeg));
                    sb.Append(']');
                    if (i < sampleCount - 1) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append("  ");
            }
            sb.Append("]\n}\n");

            return sb.ToString();
        }

        public static bool TryDeserializeJson(string json, out DeathrunGhostRecording recording)
        {
            recording = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            if (!DeathrunMiniJson.TryParse(json, out object parsed, out string _) ||
                !(parsed is Dictionary<string, object> root))
            {
                return false;
            }

            int schemaVersion = DeathrunMiniJson.GetInt(root, "SchemaVersion", DeathrunGhostRecording.CurrentSchemaVersion);
            string courseName = DeathrunMiniJson.GetString(root, "CourseName", string.Empty).Trim();
            string runnerName = DeathrunMiniJson.GetString(root, "RunnerName", string.Empty).Trim();
            float totalTime = DeathrunMiniJson.GetFloat(root, "TotalTimeSec", -1f);
            int sampleRate = DeathrunMiniJson.GetInt(root, "SampleRateHz", DeathrunGhostRecording.DefaultSampleRateHz);

            if (schemaVersion <= 0 ||
                string.IsNullOrEmpty(courseName) ||
                float.IsNaN(totalTime) ||
                float.IsInfinity(totalTime) ||
                totalTime <= 0f ||
                sampleRate <= 0)
            {
                return false;
            }

            var rec = new DeathrunGhostRecording
            {
                SchemaVersion = schemaVersion,
                CourseName = courseName,
                RunnerName = runnerName,
                TotalTimeSec = totalTime,
                SampleRateHz = sampleRate
            };

            List<object> splits = DeathrunMiniJson.GetList(root, "CheckpointSplitSec");
            if (splits != null)
            {
                int maxSplits = Math.Min(splits.Count, 128);
                for (int i = 0; i < maxSplits; i++)
                {
                    if (!TryConvertFiniteFloat(splits[i], out float splitSec) || splitSec < 0f)
                    {
                        return false;
                    }

                    rec.CheckpointSplitSec.Add(splitSec);
                }
            }

            List<object> rawSamples = DeathrunMiniJson.GetList(root, "Samples");
            if (rawSamples == null)
            {
                return false;
            }

            int count = Math.Min(rawSamples.Count, DeathrunGhostRecording.MaxSampleCount);
            for (int i = 0; i < count; i++)
            {
                if (!(rawSamples[i] is List<object> tuple) || tuple.Count < 5)
                {
                    return false;
                }

                if (!TryConvertFiniteFloat(tuple[0], out float t) ||
                    !TryConvertFiniteFloat(tuple[1], out float x) ||
                    !TryConvertFiniteFloat(tuple[2], out float y) ||
                    !TryConvertFiniteFloat(tuple[3], out float z) ||
                    !TryConvertFiniteFloat(tuple[4], out float yaw) ||
                    t < 0f)
                {
                    return false;
                }

                rec.Samples.Add(new GhostSample(t, x, y, z, yaw));
            }

            recording = rec;
            return true;
        }

        public static bool SampleAtTime(
            DeathrunGhostRecording rec,
            float elapsedSec,
            out GhostSample interpolated)
        {
            interpolated = default;
            if (rec == null || rec.Samples == null || rec.Samples.Count == 0 ||
                float.IsNaN(elapsedSec) || float.IsInfinity(elapsedSec))
            {
                return false;
            }

            List<GhostSample> samples = rec.Samples;
            if (samples.Count == 1 || elapsedSec <= samples[0].TimeSec)
            {
                interpolated = samples[0];
                return true;
            }

            int lastIdx = samples.Count - 1;
            if (elapsedSec >= samples[lastIdx].TimeSec)
            {
                interpolated = samples[lastIdx];
                return true;
            }

            // Binary search for largest index lo such that samples[lo].TimeSec <= elapsedSec
            int lo = 0;
            int hi = lastIdx;
            while (lo + 1 < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (samples[mid].TimeSec <= elapsedSec)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            GhostSample a = samples[lo];
            GhostSample b = samples[hi];
            float span = b.TimeSec - a.TimeSec;
            float alpha = span > 0.00001f ? Clamp01((elapsedSec - a.TimeSec) / span) : 0f;

            interpolated = new GhostSample(
                elapsedSec,
                a.X + ((b.X - a.X) * alpha),
                a.Y + ((b.Y - a.Y) * alpha),
                a.Z + ((b.Z - a.Z) * alpha),
                LerpAngleDeg(a.YawDeg, b.YawDeg, alpha));
            return true;
        }

        public static bool ComputeCheckpointDelta(
            DeathrunGhostRecording pb,
            int checkpointIndex,
            float currentElapsedSec,
            out float deltaSec)
        {
            deltaSec = 0f;
            if (pb == null ||
                pb.CheckpointSplitSec == null ||
                checkpointIndex < 0 ||
                checkpointIndex >= pb.CheckpointSplitSec.Count ||
                float.IsNaN(currentElapsedSec) ||
                float.IsInfinity(currentElapsedSec) ||
                currentElapsedSec < 0f)
            {
                return false;
            }

            float pbSplit = pb.CheckpointSplitSec[checkpointIndex];
            if (float.IsNaN(pbSplit) || float.IsInfinity(pbSplit) || pbSplit < 0f)
            {
                return false;
            }

            deltaSec = currentElapsedSec - pbSplit;
            return true;
        }

        public static bool ShouldReplacePersonalBest(
            float runTimeSec,
            bool isFreeRun,
            DeathrunGhostRecording existingPb)
        {
            if (isFreeRun || float.IsNaN(runTimeSec) || float.IsInfinity(runTimeSec) || runTimeSec <= 0f)
            {
                return false;
            }

            if (existingPb == null || existingPb.TotalTimeSec <= 0f)
            {
                return true;
            }

            return runTimeSec < existingPb.TotalTimeSec;
        }

        public static string FormatCheckpointDeltaBadge(int checkpointIndex, float deltaSec)
        {
            string label = "CP" + (checkpointIndex + 1).ToString(CultureInfo.InvariantCulture);
            if (deltaSec <= 0f)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} {1:0.00}s [AHEAD]",
                    label,
                    deltaSec);
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} +{1:0.00}s [BEHIND]",
                label,
                deltaSec);
        }

        private static float LerpAngleDeg(float a, float b, float t)
        {
            float delta = ((b - a + 540f) % 360f) - 180f;
            if (delta < -180f) delta += 360f;
            return a + (delta * t);
        }

        private static float Clamp01(float v)
        {
            if (float.IsNaN(v) || v < 0f) return 0f;
            return v > 1f ? 1f : v;
        }

        private static bool TryConvertFiniteFloat(object raw, out float value)
        {
            value = 0f;
            if (raw == null)
            {
                return false;
            }

            if (raw is double d)
            {
                value = (float)d;
            }
            else if (raw is float f)
            {
                value = f;
            }
            else if (raw is long l)
            {
                value = l;
            }
            else if (raw is int i)
            {
                value = i;
            }
            else if (raw is string s &&
                     float.TryParse(s, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out float parsed))
            {
                value = parsed;
            }
            else
            {
                return false;
            }

            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static string FormatFloat(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v))
            {
                return "0";
            }

            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
