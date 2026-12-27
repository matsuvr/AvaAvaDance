using System;
using AvaAvaDance;
static class Program
{
    static int checks;
    static void Check(bool value, string name) { checks++; if (!value) throw new Exception(name); }
    static void Main()
    {
        Check(AudioPlacement.SampleAtFrame(0, 30, 48000) == -48000, "silence before start");
        Check(AudioPlacement.SampleAtFrame(30, 30, 48000) == 0, "start sample");
        Check(AudioPlacement.SampleAtFrame(45, 30, 48000) == 24000, "seek sample");
        Check(AudioPlacement.SampleAtFrame(600000, 0, 192000) == 3840000000L, "long audio no overflow");
        Check(AudioPlacement.ExportSampleOrigin(30, 30, 0, 48000) == 0, "export starts at clip");
        Check(AudioPlacement.ExportSampleOrigin(0, 30, 48000, 48000) == 0, "export silence duration");
        Check(AudioPlacement.ExportSampleOrigin(45, 30, 0, 44100) == 22050, "trimmed output");
        for (int f = 0; f < 1000; f++) {
            double export = AudioPlacement.ExportSampleOrigin(f, 123, 0, 48000);
            Check(Math.Abs(export - AudioPlacement.SampleAtFrame(f, 123, 48000)) < .00001, "playback export agreement");
        }
        var initial = BackdropPlacement.Normalized(null);
        Check(initial.x == 0 && initial.y == 0 && initial.scale == 1, "legacy project identity");
        var input = new BackdropPlacement { x = .2f, y = -.1f, scale = 2 };
        var copy = BackdropPlacement.Normalized(input); copy.x = 0;
        Check(input.x == .2f && copy.scale == 2, "independent snapshot");
        var invalid = BackdropPlacement.Normalized(new BackdropPlacement { x = float.NaN, y = float.PositiveInfinity, scale = 0 });
        Check(invalid.x == 0 && invalid.y == 0 && invalid.scale == 1, "invalid input identity");
        var bounded = BackdropPlacement.Normalized(new BackdropPlacement { x = 20, y = -20, scale = 1000 });
        Check(bounded.x == 10 && bounded.y == -10 && bounded.scale == 100, "bounds");
        Check(BackdropPlacement.VideoFrame(-1, 30, 90) == 0, "before video");
        Check(BackdropPlacement.VideoFrame(1.0 / 60, 30, 90) == 1, "nearest video frame at half step");
        Check(BackdropPlacement.VideoFrame(.5, 30000.0 / 1001, 90) == 15, "NTSC video");
        Check(BackdropPlacement.VideoFrame(3, 30, 90) == 89, "hold the last decoded frame at exact duration");
        Check(BackdropPlacement.VideoFrame(3, 24, 0) == 72, "stream without a reported frame count");

        VerifyTempoEstimation();
        VerifyBeatGrid();
        Console.WriteLine($"PASS: {checks} media placement assertions");
    }

    static float[] SynthesizeBeatTrack(double bpm, int sampleRate, int channels, double seconds, double offsetSeconds)
    {
        int totalSamples = (int)(sampleRate * seconds);
        var pcm = new float[totalSamples * channels];
        double period = 60.0 / bpm;
        var rng = new Random(42);
        int beatNumber = 0;
        for (double t = offsetSeconds; t < seconds; t += period, beatNumber++)
        {
            int start = (int)Math.Round(t * sampleRate);
            int length = (int)(sampleRate * 0.08);
            bool downbeat = beatNumber % 4 == 0;
            bool snare = beatNumber % 2 == 1;
            for (int i = 0; i < length && start + i < totalSamples; i++)
            {
                double local = i / (double)sampleRate;
                double env = Math.Exp(-local * 45.0);
                double kick = Math.Sin(2.0 * Math.PI * (120.0 - 70.0 * local / 0.08) * local) * (downbeat ? 0.9 : 0.65);
                double hit = snare ? (rng.NextDouble() * 2.0 - 1.0) * 0.35 * Math.Exp(-local * 65.0) : 0.0;
                float sample = (float)Math.Max(-1.0, Math.Min(1.0, (kick + hit) * env));
                for (int ch = 0; ch < channels; ch++)
                    pcm[(start + i) * channels + ch] = sample;
            }
        }
        return pcm;
    }

    static void VerifyTempoEstimation()
    {
        foreach (double target in new[] { 90.0, 120.0, 128.0, 140.0, 175.0 })
        {
            int rate = target == 128.0 ? 48000 : 44100;
            int channels = target == 128.0 ? 2 : 1;
            var pcm = SynthesizeBeatTrack(target, rate, channels, 12.0, 0.0);
            var estimate = TempoEstimator.Estimate(pcm, channels, rate);
            Check(estimate.Detected && Math.Abs(estimate.Bpm - target) <= 0.5,
                $"BPM estimation for {target} got {estimate.Bpm}");
        }

        var ninetyWithOffbeatHat = SynthesizeBeatTrack(90.0, 44100, 1, 12.0, 0.0);
        var hatRng = new Random(99);
        double halfPeriod = 30.0 / 90.0;
        for (double t = halfPeriod; t < 12.0; t += 60.0 / 90.0)
        {
            int start = (int)Math.Round(t * 44100);
            for (int i = 0; i < 600 && start + i < ninetyWithOffbeatHat.Length; i++)
                ninetyWithOffbeatHat[start + i] += (float)((hatRng.NextDouble() * 2.0 - 1.0) * 0.08 * Math.Exp(-i / 180.0));
        }
        var ninetyEst = TempoEstimator.Estimate(ninetyWithOffbeatHat, 1, 44100);
        Check(ninetyEst.Detected && Math.Abs(ninetyEst.Bpm - 90.0) <= 0.5,
            $"90 BPM with soft offbeat hats must stay near 90 BPM, got {ninetyEst.Bpm}");

        double shiftedOffset = 0.18;
        var shifted = SynthesizeBeatTrack(120.0, 44100, 1, 12.0, shiftedOffset);
        var shiftedEst = TempoEstimator.Estimate(shifted, 1, 44100);
        double beatDur = 60.0 / 120.0;
        double phaseErr = Math.Abs(shiftedEst.OffsetSeconds - shiftedOffset);
        phaseErr = Math.Min(phaseErr, beatDur - phaseErr);
        Check(shiftedEst.Detected && Math.Abs(shiftedEst.Bpm - 120.0) <= 0.5 && phaseErr <= 0.025,
            $"Shifted offset estimation: bpm={shiftedEst.Bpm}, offset={shiftedEst.OffsetSeconds:0.000}, err={phaseErr:0.000}");

        var silence = new float[44100 * 8];
        Check(!TempoEstimator.Estimate(silence, 1, 44100).Detected, "silence must not report BPM");

        var steadySine = new float[44100 * 8];
        for (int i = 0; i < steadySine.Length; i++)
            steadySine[i] = (float)(0.5 * Math.Sin(2.0 * Math.PI * 440.0 * i / 44100.0));
        Check(!TempoEstimator.Estimate(steadySine, 1, 44100).Detected, "steady tone must not report BPM");

        var tooShort = SynthesizeBeatTrack(120.0, 44100, 1, 1.0, 0.0);
        Check(!TempoEstimator.Estimate(tooShort, 1, 44100).Detected, "too-short clip must not report BPM");
    }

    static void VerifyBeatGrid()
    {
        var frameMode = new BeatGrid(false, 120.0, 0, 0.0, 1);
        Check(!frameMode.IsActive, "disabled grid is inactive");
        Check(frameMode.SnapFrame(7, 600000) == 7, "frame mode preserves frame");
        Check(frameMode.SnapPosition(7.9, 600000) == 7, "frame mode floors cursor position");
        Check(frameMode.StepFrame(10, 1, 600000) == 11 && frameMode.StepFrame(10, -1, 600000) == 9, "frame mode steps by 1");
        Check(frameMode.VisibleMarkers(0, 100).Length == 0, "frame mode emits no beat markers");

        var quarter = new BeatGrid(true, 120.0, 0, 0.0, 1);
        Check(quarter.IsActive, "120 BPM beat grid is active");
        Check(quarter.SnapFrame(0, 600000) == 0 && quarter.SnapFrame(7, 600000) == 0 &&
            quarter.SnapFrame(8, 600000) == 15 && quarter.SnapFrame(22, 600000) == 15 &&
            quarter.SnapFrame(23, 600000) == 30, "120 BPM quarter-note snapping");
        Check(quarter.StepFrame(0, 1, 600000) == 15 && quarter.StepFrame(15, 1, 600000) == 30 &&
            quarter.StepFrame(20, 1, 600000) == 30 && quarter.StepFrame(20, -1, 600000) == 15 &&
            quarter.StepFrame(15, -1, 600000) == 0 && quarter.StepFrame(0, -1, 600000) == 0, "quarter-note stepping");

        var eighth = new BeatGrid(true, 120.0, 10, 0.1, 2);
        Check(eighth.AnchorFrame() == 13.0, "anchor combines origin frame and offset seconds");
        Check(eighth.SnapFrame(13, 600000) == 13 && eighth.SnapFrame(20, 600000) == 21 &&
            eighth.SnapFrame(28, 600000) == 28, "eighth-note snapping with origin and offset");
        int stepped = eighth.StepFrame(13, 1, 600000);
        Check(stepped == 21 && eighth.StepFrame(stepped, 1, 600000) == 28 &&
            eighth.StepFrame(28, -1, 600000) == 21, "eighth-note stepping");

        var markers = quarter.VisibleMarkers(0, 60);
        Check(markers.Length == 5 && markers[0].Frame == 0 && markers[0].IsBar && markers[0].Bar == 1 && markers[0].Beat == 1 &&
            markers[1].Frame == 15 && markers[1].IsBeat && !markers[1].IsBar && markers[1].Beat == 2 &&
            markers[4].Frame == 60 && markers[4].IsBar && markers[4].Bar == 2 && markers[4].Beat == 1,
            "bar and beat marker levels");

        var dense = new BeatGrid(true, 400.0, 0, 0.0, 4);
        var denseMarkers = dense.VisibleMarkers(0, 30);
        for (int i = 1; i < denseMarkers.Length; i++)
            Check(denseMarkers[i].Frame > denseMarkers[i - 1].Frame, "dense beat markers deduplicate frames");

        var invalid = new BeatGrid(true, double.NaN, -5, double.PositiveInfinity, 9);
        Check(!invalid.IsActive && invalid.OriginFrame == 0 && invalid.OffsetSeconds == 0 && invalid.Subdivision == 1,
            "invalid beat grid parameters normalize safely");
    }
}
