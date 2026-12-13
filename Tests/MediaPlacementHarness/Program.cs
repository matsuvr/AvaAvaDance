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
        Console.WriteLine($"PASS: {checks} media placement assertions");
    }
}
