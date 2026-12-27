using System;
using System.Collections.Generic;

namespace AvaAvaDance
{
    /// <summary>Result of estimating tempo and downbeat phase from PCM audio.</summary>
    internal readonly struct BeatEstimate
    {
        public readonly float Bpm;
        public readonly double OffsetSeconds;
        public readonly float Confidence;

        public BeatEstimate(float bpm, double offsetSeconds, float confidence)
        {
            Bpm = bpm;
            OffsetSeconds = offsetSeconds;
            Confidence = confidence;
        }

        public bool Detected => Bpm >= BeatGrid.MinBpm && Bpm <= BeatGrid.MaxBpm;
    }

    /// <summary>Single timeline grid marker aligned to a beat or beat subdivision.</summary>
    internal readonly struct BeatMarker
    {
        public readonly int Frame;
        public readonly int Bar;
        public readonly int Beat;
        public readonly int SubdivisionIndex;

        public BeatMarker(int frame, int bar, int beat, int subdivisionIndex)
        {
            Frame = frame;
            Bar = bar;
            Beat = beat;
            SubdivisionIndex = subdivisionIndex;
        }

        public bool IsBeat => SubdivisionIndex == 0;
        public bool IsBar => SubdivisionIndex == 0 && Beat == 1;
        public int Level => IsBar ? 2 : IsBeat ? 1 : 0;
    }

    /// <summary>Immutable beat-grid configuration for timeline snapping, stepping and drawing.</summary>
    internal readonly struct BeatGrid
    {
        public const double MinBpm = 20.0;
        public const double MaxBpm = 400.0;
        public const double DefaultBpm = 120.0;
        public const int BeatsPerBar = 4;
        public static readonly int[] Subdivisions = { 1, 2, 4, 3 };

        public readonly bool Enabled;
        public readonly double Bpm;
        public readonly int OriginFrame;
        public readonly double OffsetSeconds;
        public readonly int Subdivision;

        public BeatGrid(bool enabled, double bpm, int originFrame, double offsetSeconds, int subdivision)
        {
            Bpm = NormalizeBpm(bpm);
            Enabled = enabled && Bpm >= MinBpm;
            OriginFrame = originFrame < 0 ? 0 : originFrame;
            OffsetSeconds = NormalizeOffset(offsetSeconds);
            Subdivision = NormalizeSubdivision(subdivision);
        }

        public bool IsActive => Enabled && Bpm >= MinBpm && Bpm <= MaxBpm;

        public static double NormalizeBpm(double bpm) =>
            double.IsNaN(bpm) || double.IsInfinity(bpm) || bpm < MinBpm || bpm > MaxBpm ? 0.0 : bpm;

        public static double NormalizeOffset(double offsetSeconds)
        {
            if (double.IsNaN(offsetSeconds) || double.IsInfinity(offsetSeconds)) return 0.0;
            return Math.Max(-3600.0, Math.Min(3600.0, offsetSeconds));
        }

        public static int NormalizeSubdivision(int subdivision) =>
            subdivision == 1 || subdivision == 2 || subdivision == 3 || subdivision == 4 ? subdivision : 1;

        public double FramesPerBeat(int fps = 30) => fps * 60.0 / Bpm;

        public double FramesPerStep(int fps = 30) => FramesPerBeat(fps) / Subdivision;

        public double AnchorFrame(int fps = 30) => OriginFrame + OffsetSeconds * fps;

        public int SnapFrame(int frame, int maxFrame, int fps = 30)
        {
            int clamped = Clamp(frame, 0, maxFrame);
            if (!IsActive) return clamped;
            return SnapPosition(clamped, maxFrame, fps);
        }

        public int SnapPosition(double exactFrame, int maxFrame, int fps = 30)
        {
            if (!IsActive) return Clamp((int)Math.Floor(exactFrame), 0, maxFrame);
            double step = FramesPerStep(fps);
            double anchor = AnchorFrame(fps);
            long index = (long)Math.Round((exactFrame - anchor) / step, MidpointRounding.AwayFromZero);
            int snapped = FrameAtStep(anchor, step, index);
            if (snapped < 0)
            {
                long first = (long)Math.Ceiling(-anchor / step);
                while (FrameAtStep(anchor, step, first) < 0) first++;
                snapped = FrameAtStep(anchor, step, first);
            }
            else if (snapped > maxFrame)
            {
                long last = (long)Math.Floor((maxFrame - anchor) / step);
                while (FrameAtStep(anchor, step, last) > maxFrame) last--;
                snapped = FrameAtStep(anchor, step, last);
            }
            return Clamp(snapped, 0, maxFrame);
        }

        public int StepFrame(int currentFrame, int direction, int maxFrame, int fps = 30)
        {
            int sign = Math.Sign(direction);
            if (sign == 0) return Clamp(currentFrame, 0, maxFrame);
            if (!IsActive) return Clamp(currentFrame + sign, 0, maxFrame);
            int current = Clamp(currentFrame, 0, maxFrame);
            double step = FramesPerStep(fps);
            double anchor = AnchorFrame(fps);
            long index = sign > 0
                ? (long)Math.Floor((current - anchor) / step)
                : (long)Math.Ceiling((current - anchor) / step);
            while (true)
            {
                index += sign;
                int candidate = FrameAtStep(anchor, step, index);
                if (sign > 0)
                {
                    if (candidate > maxFrame) return maxFrame;
                    if (candidate > current) return candidate;
                }
                else
                {
                    if (candidate < 0) return 0;
                    if (candidate < current) return candidate;
                }
            }
        }

        public BeatMarker[] VisibleMarkers(int firstFrame, int lastFrame, int fps = 30)
        {
            if (!IsActive || lastFrame < firstFrame) return Array.Empty<BeatMarker>();
            int first = Math.Max(0, firstFrame);
            int last = Math.Max(first, lastFrame);
            double step = FramesPerStep(fps);
            double anchor = AnchorFrame(fps);
            long start = (long)Math.Floor((first - 1.0 - anchor) / step);
            long end = (long)Math.Ceiling((last + 1.0 - anchor) / step);
            var markers = new List<BeatMarker>();
            for (long i = start; i <= end; i++)
            {
                int frame = FrameAtStep(anchor, step, i);
                if (frame < first || frame > last) continue;
                long beatIndex = FloorDiv(i, Subdivision);
                int subIndex = (int)(i - beatIndex * Subdivision);
                long barIndex = FloorDiv(beatIndex, BeatsPerBar);
                int beatInBar = (int)(beatIndex - barIndex * BeatsPerBar) + 1;
                int bar = (int)(barIndex >= 0 ? barIndex + 1 : barIndex);
                var marker = new BeatMarker(frame, bar, beatInBar, subIndex);
                if (markers.Count > 0 && markers[markers.Count - 1].Frame == frame)
                {
                    if (marker.Level > markers[markers.Count - 1].Level)
                        markers[markers.Count - 1] = marker;
                }
                else markers.Add(marker);
            }
            return markers.ToArray();
        }

        static int FrameAtStep(double anchor, double step, long index) =>
            (int)Math.Round(anchor + index * step, MidpointRounding.AwayFromZero);

        static long FloorDiv(long value, long divisor)
        {
            long q = value / divisor;
            long r = value % divisor;
            return r < 0 ? q - 1 : q;
        }

        static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
    }

    /// <summary>Estimates BPM and beat phase from PCM audio using spectral flux and comb correlation.</summary>
    internal static class TempoEstimator
    {
        const double MinEstimatedBpm = 60.0;
        const double MaxEstimatedBpm = 200.0;
        const double PreferredBpm = 128.0;
        const double PriorSigma = 0.85;
        const int TargetRate = 11025;
        const int FftSize = 256;
        const int HopSize = 128;
        const int MaxAnalyzedSeconds = 180;

        static readonly double[] HannWindow = BuildHannWindow();

        static double[] BuildHannWindow()
        {
            var window = new double[FftSize];
            for (int i = 0; i < FftSize; i++)
                window[i] = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (FftSize - 1)));
            return window;
        }

        public static BeatEstimate Estimate(float[] interleaved, int channels, int sampleRate)
        {
            if (interleaved == null || channels < 1 || sampleRate < 1) return default;
            int totalSamples = interleaved.Length / channels;
            return Estimate(totalSamples, channels, sampleRate, (offset, buffer, frameCount) =>
            {
                int copy = Math.Min(frameCount, totalSamples - offset) * channels;
                if (copy <= 0) return false;
                Array.Copy(interleaved, offset * channels, buffer, 0, copy);
                return true;
            });
        }

        public static BeatEstimate Estimate(int totalSamples, int channels, int sampleRate,
            Func<int, float[], int, bool> readSamples)
        {
            if (totalSamples < 1 || channels < 1 || channels > 8 || sampleRate < 1 || readSamples == null)
                return default;
            int decimation = Math.Max(1, sampleRate / TargetRate);
            double effectiveRate = (double)sampleRate / decimation;
            double onsetRate = effectiveRate / HopSize;
            long analyzedSamples = Math.Min((long)totalSamples, (long)sampleRate * MaxAnalyzedSeconds);
            long decimatedLength = analyzedSamples / decimation;
            if (decimatedLength < FftSize + HopSize) return default;
            int onsetCount = (int)((decimatedLength - FftSize) / HopSize) + 1;
            if (onsetCount < (int)Math.Ceiling(onsetRate * 3.0)) return default;

            var onset = ComputeOnsetEnvelope(analyzedSamples, channels, decimation, effectiveRate, onsetCount, readSamples, out double avgBandSum);
            if (onset == null) return default;
            NormalizeOnsetEnvelope(onset, onsetRate, out double maxOnset);
            if (maxOnset < 0.01 || avgBandSum > 0.0 && maxOnset < avgBandSum * 0.05) return default;

            int minLag = Math.Max(2, (int)Math.Floor(onsetRate * 60.0 / MaxEstimatedBpm));
            int maxLag = (int)Math.Ceiling(onsetRate * 60.0 / MinEstimatedBpm);
            if (onset.Length <= maxLag + 2) return default;
            int acfLimit = Math.Min(onset.Length - 1, maxLag * 3 + 2);
            var acf = ComputeAutocorrelation(onset, acfLimit);

            int clampedMaxLag = Math.Min(maxLag, acfLimit);
            double peakAcf = 0.0, sumAcf = 0.0;
            int countAcf = 0;
            for (int lag = minLag; lag <= clampedMaxLag; lag++)
            {
                if (acf[lag] > peakAcf) peakAcf = acf[lag];
                sumAcf += acf[lag];
                countAcf++;
            }
            double meanAcf = countAcf > 0 ? sumAcf / countAcf : 0.0;
            if (peakAcf <= 1e-9 || meanAcf > 0.0 && peakAcf / meanAcf < 1.35) return default;

            int bestLag = SelectBestLag(acf, minLag, clampedMaxLag, acfLimit, onsetRate);
            double refinedLag = ParabolicPeak(acf, bestLag, minLag, clampedMaxLag);
            double period = RefinePeriodAndPhase(onset, refinedLag, onsetRate, out double phase, out double combScore);
            if (period <= 0.0) return default;

            double rawBpm = 60.0 * onsetRate / period;
            if (rawBpm < MinEstimatedBpm - 0.5 || rawBpm > MaxEstimatedBpm + 0.5) return default;
            float bpm = (float)(Math.Round(rawBpm * 10.0) / 10.0);
            double beatDuration = 60.0 / bpm;
            double offsetSeconds = (phase * HopSize + FftSize * 0.25) / effectiveRate;
            offsetSeconds = ((offsetSeconds % beatDuration) + beatDuration) % beatDuration;
            if (beatDuration - offsetSeconds < 0.005) offsetSeconds = 0.0;
            float confidence = (float)Math.Min(1.0, Math.Max(0.0, combScore / Math.Max(1e-6, maxOnset)));
            return new BeatEstimate(bpm, offsetSeconds, confidence);
        }

        static readonly int[] BandEdges = { 1, 3, 6, 11, 21, 41, 81, FftSize / 2 + 1 };
        static readonly double[] BandWeights = { 1.6, 1.5, 1.2, 1.0, 0.8, 0.5, 0.35 };

        static double[] ComputeOnsetEnvelope(long analyzedSamples, int channels, int decimation, double effectiveRate,
            int onsetCount, Func<int, float[], int, bool> readSamples, out double avgBandSum)
        {
            avgBandSum = 0.0;
            var onset = new double[onsetCount];
            var frameBuffer = new double[FftSize];
            var real = new double[FftSize];
            var imag = new double[FftSize];
            int bandCount = BandWeights.Length;
            var prevBand = new double[bandCount];
            int blockFrames = Math.Max(decimation, 8192 / decimation * decimation);
            var pcm = new float[blockFrames * channels];
            int filled = 0, outIndex = 0;
            bool hasPrevious = false;
            double invDecimChannel = 1.0 / (decimation * channels);
            double bandSumTotal = 0.0;

            for (long pos = 0; pos < analyzedSamples && outIndex < onsetCount; pos += blockFrames)
            {
                int count = (int)Math.Min(blockFrames, analyzedSamples - pos);
                if (!readSamples((int)pos, pcm, count)) return null;
                int complete = count / decimation * decimation;
                for (int i = 0; i < complete && outIndex < onsetCount; i += decimation)
                {
                    double sum = 0.0;
                    int baseIndex = i * channels;
                    int endIndex = baseIndex + decimation * channels;
                    for (int s = baseIndex; s < endIndex; s++) sum += pcm[s];
                    frameBuffer[filled++] = sum * invDecimChannel;
                    if (filled < FftSize) continue;

                    for (int k = 0; k < FftSize; k++)
                    {
                        real[k] = frameBuffer[k] * HannWindow[k];
                        imag[k] = 0.0;
                    }
                    Fft(real, imag);
                    double flux = 0.0, frameBands = 0.0;
                    for (int band = 0; band < bandCount; band++)
                    {
                        int lo = BandEdges[band], hi = BandEdges[band + 1];
                        double energy = 0.0;
                        for (int bin = lo; bin < hi; bin++)
                            energy += real[bin] * real[bin] + imag[bin] * imag[bin];
                        double rms = Math.Sqrt(energy / (hi - lo)) / FftSize;
                        double mag = Math.Log(1.0 + 10.0 * rms);
                        frameBands += mag * BandWeights[band];
                        if (hasPrevious && mag > prevBand[band])
                            flux += (mag - prevBand[band]) * BandWeights[band];
                        prevBand[band] = mag;
                    }
                    bandSumTotal += frameBands;
                    onset[outIndex++] = flux;
                    hasPrevious = true;
                    Array.Copy(frameBuffer, HopSize, frameBuffer, 0, FftSize - HopSize);
                    filled = FftSize - HopSize;
                }
            }
            avgBandSum = outIndex > 0 ? bandSumTotal / outIndex : 0.0;
            return onset;
        }

        static void NormalizeOnsetEnvelope(double[] onset, double onsetRate, out double maxOnset)
        {
            int n = onset.Length;
            var prefix = new double[n + 1];
            for (int i = 0; i < n; i++) prefix[i + 1] = prefix[i] + onset[i];
            int radius = Math.Max(2, (int)Math.Round(onsetRate * 0.25));
            maxOnset = 0.0;
            for (int i = 0; i < n; i++)
            {
                int lo = Math.Max(0, i - radius);
                int hi = Math.Min(n - 1, i + radius);
                double mean = (prefix[hi + 1] - prefix[lo]) / (hi - lo + 1);
                double value = Math.Max(0.0, onset[i] - mean);
                onset[i] = value;
                if (value > maxOnset) maxOnset = value;
            }
        }

        static double[] ComputeAutocorrelation(double[] onset, int maxLag)
        {
            int n = onset.Length;
            var acf = new double[maxLag + 1];
            for (int lag = 1; lag <= maxLag; lag++)
            {
                double sum = 0.0;
                int limit = n - lag;
                for (int i = 0; i < limit; i++) sum += onset[i] * onset[i + lag];
                acf[lag] = limit > 0 ? sum / limit : 0.0;
            }
            return acf;
        }

        static int SelectBestLag(double[] acf, int minLag, int maxLag, int acfLimit, double onsetRate)
        {
            int bestLag = minLag;
            double bestScore = -1.0;
            for (int lag = minLag; lag <= maxLag; lag++)
            {
                double bpm = 60.0 * onsetRate / lag;
                double octaves = Math.Log(bpm / PreferredBpm) / Math.Log(2.0);
                double prior = Math.Exp(-0.5 * (octaves / PriorSigma) * (octaves / PriorSigma));
                double harmonic = acf[lag];
                if (lag * 2 <= acfLimit) harmonic += 0.35 * acf[lag * 2];
                if (lag * 3 <= acfLimit) harmonic += 0.15 * acf[lag * 3];
                double score = harmonic * prior;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestLag = lag;
                }
            }
            double bestBpm = 60.0 * onsetRate / bestLag;
            int half = bestLag / 2;
            if (bestBpm <= 105.0 && half >= minLag)
            {
                int bestHalf = half;
                double halfPeak = acf[half];
                for (int d = -1; d <= 1; d++)
                {
                    int candidate = half + d;
                    if (candidate >= minLag && candidate <= maxLag && acf[candidate] > halfPeak)
                    {
                        halfPeak = acf[candidate];
                        bestHalf = candidate;
                    }
                }
                if (halfPeak >= acf[bestLag] * 0.55) bestLag = bestHalf;
            }
            return bestLag;
        }

        static double ParabolicPeak(double[] values, int index, int minIndex, int maxIndex)
        {
            if (index <= minIndex || index >= maxIndex) return index;
            double left = values[index - 1], center = values[index], right = values[index + 1];
            double denom = left - 2.0 * center + right;
            if (Math.Abs(denom) < 1e-12) return index;
            double shift = 0.5 * (left - right) / denom;
            return index + Math.Max(-0.5, Math.Min(0.5, shift));
        }

        static double RefinePeriodAndPhase(double[] onset, double initialPeriod, double onsetRate,
            out double bestPhase, out double bestScore)
        {
            double minPeriod = onsetRate * 60.0 / MaxEstimatedBpm;
            double maxPeriod = onsetRate * 60.0 / MinEstimatedBpm;
            double low = Math.Max(minPeriod, initialPeriod - 1.0);
            double high = Math.Min(maxPeriod, initialPeriod + 1.0);
            double bestPeriod = Math.Max(minPeriod, Math.Min(maxPeriod, initialPeriod));
            bestPhase = 0.0;
            bestScore = -1.0;

            for (double period = low; period <= high + 1e-9; period += 0.05)
            {
                double phaseStep = Math.Max(0.25, period / 64.0);
                for (double phase = 0.0; phase < period; phase += phaseStep)
                {
                    double score = CombScore(onset, period, phase);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestPeriod = period;
                        bestPhase = phase;
                    }
                }
            }

            double fineLow = Math.Max(minPeriod, bestPeriod - 0.06);
            double fineHigh = Math.Min(maxPeriod, bestPeriod + 0.06);
            double centerPhase = bestPhase;
            for (double period = fineLow; period <= fineHigh + 1e-9; period += 0.005)
            {
                for (double delta = -1.0; delta <= 1.0 + 1e-9; delta += 0.1)
                {
                    double phase = ((centerPhase + delta) % period + period) % period;
                    double score = CombScore(onset, period, phase);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestPeriod = period;
                        bestPhase = phase;
                    }
                }
            }
            return bestPeriod;
        }

        static double CombScore(double[] onset, double period, double phase)
        {
            double sum = 0.0;
            int beats = 0;
            int last = onset.Length - 2;
            for (double pos = phase; pos <= last; pos += period)
            {
                int idx = (int)pos;
                double frac = pos - idx;
                double value = onset[idx] * (1.0 - frac) + onset[idx + 1] * frac;
                if (idx > 0) value += 0.25 * onset[idx - 1];
                if (idx + 2 < onset.Length) value += 0.25 * onset[idx + 2];
                sum += value;
                beats++;
            }
            return beats > 0 ? sum / beats : 0.0;
        }

        static void Fft(double[] real, double[] imag)
        {
            int n = real.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j)
                {
                    double tr = real[i]; real[i] = real[j]; real[j] = tr;
                    double ti = imag[i]; imag[i] = imag[j]; imag[j] = ti;
                }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double angle = -2.0 * Math.PI / len;
                double wLenRe = Math.Cos(angle), wLenIm = Math.Sin(angle);
                for (int i = 0; i < n; i += len)
                {
                    double wRe = 1.0, wIm = 0.0;
                    int half = len >> 1;
                    for (int j = 0; j < half; j++)
                    {
                        int u = i + j, v = u + half;
                        double vr = real[v] * wRe - imag[v] * wIm;
                        double vi = real[v] * wIm + imag[v] * wRe;
                        real[v] = real[u] - vr;
                        imag[v] = imag[u] - vi;
                        real[u] += vr;
                        imag[u] += vi;
                        double nextRe = wRe * wLenRe - wIm * wLenIm;
                        wIm = wRe * wLenIm + wIm * wLenRe;
                        wRe = nextRe;
                    }
                }
            }
        }
    }
}
