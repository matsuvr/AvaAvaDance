using System.Text.Json;
using AvaAvaDance;

static class Program
{
    static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    static IEnumerable<int> Frames(int mask) =>
        Enumerable.Range(0, 31).Where(f => (mask & (1 << f)) != 0);

    static void Playback(int[] v)
    {
        int cursor = v[1], end = v[2];
        var range = v[0] switch {
            0 => PlaybackRange.Specified(cursor, end),
            1 => PlaybackRange.FromCurrent(cursor, end),
            2 => PlaybackRange.FromBeginning(end),
            3 => PlaybackRange.BetweenBookmarks(cursor, end, Frames(v[3])),
            _ => throw new InvalidDataException("Unknown playback mode")
        };
        Require((range.First, range.Last, range.RepeatFirst) == (v[6], v[7], v[8]), "range endpoints");
        var actual = range.At(v[5], v[4] == 1);
        Require((actual.Frame, actual.Cycle, actual.Finished) == (v[9], (long)v[10], v[11] == 1),
            $"playback sample was {actual.Frame}/{actual.Cycle}/{actual.Finished}");
    }

    static void Transport(int[] v)
    {
        static string Limit(int value) => value switch {
            -2 => "invalid",
            -1 => " ",
            > 3 => (PlaybackRange.FrameLimit + 1).ToString(),
            _ => value.ToString()
        };
        bool ok = PlaybackRange.TryTransport(Limit(v[0]), Limit(v[1]), v[2], v[3], out var range);
        Require(ok == (v[4] == 1), "transport bounds validation");
        if (ok) Require((range.First, range.Last, range.RepeatFirst) == (v[5], v[6], v[7]), "transport mode and endpoints");
    }

    static void Retime(int[] v)
    {
        var original = Frames(v[0]).ToDictionary(f => f, f => f + 1);
        var keys = new Dictionary<int,int>(original);
        var selected = Frames(v[1]).ToArray();
        int frameCount = (v.Length - 9) / 2;
        int maxFrame = frameCount - 1;
        KeyRetiming.Plan<int> plan;
        try { plan = KeyRetiming.Scale(keys, selected, v[2], v[3] / 2.0, maxFrame, v[4] == 1); }
        catch (ArgumentOutOfRangeException) when (v[5] == 0)
        {
            Require(keys.Count == original.Count && original.All(k => keys[k.Key] == k.Value), "rejected plan changed input");
            return;
        }
        Require(v[5] == 1, "accepted an out-of-range destination");
        Require(plan.Destinations.SequenceEqual(Frames(v[6])), "destination set");
        Require((plan.InputCount, plan.MergedCount, plan.OverwrittenCount) ==
            (selected.Length, v[7], v[8]), "retiming counts");
        foreach (var change in plan.Changes)
        {
            Require(keys.TryGetValue(change.Frame, out var old) == change.HasBefore &&
                (!change.HasBefore || old == change.Before), "before image");
            if (change.HasAfter) keys[change.Frame] = change.After; else keys.Remove(change.Frame);
        }
        Require(keys.Keys.All(f => f >= 0 && f <= maxFrame), "wrote outside frame range");
        for (int f = 0; f <= maxFrame; f++)
        {
            int expected = v[9 + f];
            int destination = v[9 + frameCount + f];
            Require(plan.DestinationOf(f) == (destination < 0 ? (int?)null : destination),
                $"source mapping at frame {f}");
            Require(keys.TryGetValue(f, out int actual) == (expected != 0) &&
                actual == expected, $"payload at frame {f}");
        }
        foreach (var change in plan.Changes.Reverse())
            if (change.HasBefore) keys[change.Frame] = change.Before; else keys.Remove(change.Frame);
        Require(keys.Count == original.Count && original.All(k => keys[k.Key] == k.Value), "undo result");
    }

    static void Bake(int[] v)
    {
        try { PhysicsBakeRange.Validate(v[0], v[1], v[6], v[2], v[3]); }
        catch (ArgumentException) when (v[4] == 0) { return; }
        Require(v[4] == 1, "accepted invalid bake range or budget");
        Require(PhysicsBakeRange.Guards(v[0], v[1], v[6]).SequenceEqual(Frames(v[5])), "guard frames");
    }

    static void Paste(int[] v)
    {
        string[] missing = Enumerable.Range(1, v[1]).Select(i => $"row {i}").ToArray();
        var keys = v.Skip(6).Select(key => (Track: key / 1000, Layer: Id(key / 100), Source: Id(key / 10), Frame: key % 10));
        static string Id(int digit) => digit % 10 == 0 ? null : (digit % 10).ToString();
        static string Range(int first, int last) => first == last ? $"{first}" : $"{first}～{last}";
        string expected = v[0] == 0 ? "貼り付け　変更なし" : $"貼り付け　{v[0]} 個のキー";
        if (v[2] >= 0) expected += $"　｜　フレーム {Range(v[2], v[3])}";
        if (v[4] >= 0) expected += $"　｜　ソース内フレーム {Range(v[4], v[5])}";
        if (v[1] != 0) expected += $"　｜　貼付先を特定できなかった行　{v[1]}件　{string.Join("、", missing)}";
        Require(PasteFeedback.Message(keys, missing) == expected, "paste destination count, frame ranges and missing rows");
    }

    static void EffectPath(int[] v)
    {
        string[] references = { "image.png", @"..\image.png", "../../image.png", "/image.png",
            @"\\server\share\image.png", "NUL.png", "image.png:stream" };
        string root = Path.GetFullPath("effects");
        string folder = Path.Combine(root, "includes");
        string path;
        try { path = Ava.Extensions.BoundedFile.ResolveRelative(root, folder, references[v[0]]); }
        catch (InvalidDataException) when (v[1] == 0) { return; }
        Require(v[1] == 1 && path == Path.Combine(v[0] == 0 ? folder : root, "image.png"),
            "effect image reference");
    }

    static void Replay(string kind, int[] v)
    {
        switch (kind)
        {
            case "effectPath": EffectPath(v); break;
            case "promptUsage":
                var usage = new MotionSuggestionPromptUsage(v[0] == 1, v[1], v[2], v[3]);
                Require(usage.WithinInputLimit == (v[4] == 1) && usage.Fits == (v[5] == 1),
                    "motion suggestion prompt limits");
                break;
            case "desktop":
                var delivery = new DesktopDelivery();
                for (int i = 0; i < v[2]; i++) delivery.Resize();
                if (v[0] == 0) delivery.Close();
                Require(delivery.AcceptInput(v[3], v[1]) == (v[6] == 1), "desktop action routing");
                Require(delivery.AcceptFrame(v[5], v[4], v[1]) == (v[7] == 1), "desktop viewport delivery");
                Require(delivery.AcceptMeasurement(v[5], v[4], v[1]) == (v[7] == 1), "desktop measured layout");
                break;
            case "desktopCapture":
                var capture = new DesktopDelivery();
                for (int i = 0; i < v[2]; i++) capture.Resize();
                if (v[0] == 0) capture.Close();
                Require((capture.AcceptFrame(v[5], v[4], v[1]) &&
                    (v[6] == 0 || DesktopDelivery.AcceptWindow(v[6], v[3]))) == (v[7] == 1), "WPF capture lifetime");
                break;
            case "desktopMenu":
                Require(DesktopDelivery.AcceptMenu(v[0], v[1]) == (v[2] == 1), "context command identity");
                break;
            case "desktopWindow":
                bool currentWindow = DesktopDelivery.AcceptWindow(v[0], v[1]);
                Require(currentWindow == (v[4] == 1), "auxiliary window lifetime");
                Require((currentWindow && DesktopDelivery.AcceptRevision(v[2], v[3])) == (v[5] == 1), "extension control revision");
                break;
            case "play": Playback(v); break;
            case "footContact":
                Require(FootContact.NearFloor(v[0] / 1000f, v[1] / 1000f, v[2] / 1000f, v[3], v[4] == 1) ==
                    (v[5] == 1), "foot height, velocity or contact hysteresis");
                break;
            case "workspaceLanguage":
                string[] regions = { "ja_JP", "zh_CN", "zh_TW", "ko_KR", "en_US", "es_ES", "fr_FR", "de_DE", "ar_SA", "ru_RU" };
                string Input(int code) => code switch { 0 => "", -1 => "unknown", _ => regions[code - 1] };
                Require(WorkspaceLanguages.Resolve(Input(v[0]), Input(v[1])) == WorkspaceLanguages.Codes[v[2] - 1],
                    "the language override takes precedence over the Windows display language");
                Require(WorkspaceLanguages.Resolve(" ZH-hK ", "ja") == "zh-Hant" &&
                    WorkspaceLanguages.Resolve("zh-Hans-HK", "ja") == "zh-Hans" &&
                    WorkspaceLanguages.Resolve("zh-Hant", "ja") == "zh-Hant", "Chinese script and region selection");
                break;
            case "transport": Transport(v); break;
            case "layout":
                var layout = WindowPlacement.WorkspaceDefaults(v[0], v[1], v[2]);
                Require(layout == (v[4], v[5], v[6]), "workspace preference bounds");
                Require(WindowPlacement.StackWorkspace(layout.preset, v[3]) == (v[7] == 1), "workspace stacking");
                Require(WindowPlacement.ViewportShare(layout.preset, layout.viewport) == v[8], "workspace viewport share");
                break;
            case "window":
                Require(WindowPlacement.Fit(v[0], v[1], v[2], v[3], v[4], v[5] == 1) == (v[6], v[7]), "window placement");
                break;
            case "retime": Retime(v); break;
            case "ripple":
                int[] shifted;
                try
                {
                    var range = new RippleRange(v[1], v[2], v[3]);
                    shifted = Frames(v[0]).Select(range.Shift).ToArray();
                }
                catch (ArgumentOutOfRangeException) when (v[4] == 0)
                {
                    Require(v[5] == v[0], "rejected ripple preserves input");
                    break;
                }
                Require(v[4] == 1 && shifted.SequenceEqual(Frames(v[5])), "shift all marks at and after insertion");
                break;
            case "bake": Bake(v); break;
            case "package": Require(PackageProbe.Check(v), "published package assets"); break;
            case "archive": FileFormatProbe.Archive(v); break;
            case "shaderManifest": FileFormatProbe.Manifest(v); break;
            case "videoFrame":
                Require(BackdropPlacement.VideoFrame(v[0] / 60.0, v[1], (ulong)v[2]) == v[3],
                    "background video frame");
                break;
            case "audio":
                Require(AudioPlacement.SampleAtFrame(v[0], v[1], v[2]) == v[4], "audio sample");
                Require(Math.Abs(AudioPlacement.ExportSampleOrigin(v[0], v[1], v[3], v[2]) - v[5] / 48000.0)
                    < 1e-8, "export audio sample");
                break;
            case "output":
                var preset = new OutputPreset {name = "probe", width = v[0], height = v[1], fps = v[2]};
                Require(OutputPreset.ValidMovieSize(v[0], v[1]) == (v[3] == 1) &&
                    OutputPreset.ValidRate(v[2]) == (v[4] == 1) && preset.Valid == (v[5] == 1), "output preset");
                break;
            case "movieBackdrop":
                bool output = v[0] != 0;
                var backdrop = MovieOutputView.Backdrop(output, v[1] == 1, v[2] == 1, v[3] == 1, v[4] == 1, v[5] == 1);
                Require(((int)backdrop.Kind, backdrop.Black, MovieOutputView.GridVisible(output, v[6] == 1)) ==
                    (v[7], v[8] == 1, v[9] == 1), "editor, preview and encoded backdrop and grid");
                break;
            case "movieThumbnail":
                Require(MovieOutputView.ThumbnailSize(v[0], v[1]) == (v[2], v[3]), "bounded thumbnail size");
                Require(Math.Abs((double)MovieOutputView.Aspect(v[0], v[1]) * v[1] - v[0]) <= v[0] * 1e-6,
                    "camera aspect ratio uses the requested output size");
                break;
            case "pasteFeedback": Paste(v); break;
            case "hooks":
                Require(new DanceApp().ProbeHooks(v[0], v[1], v[2], v[3], v[4]).SequenceEqual(v.Skip(5)),
                    "hook dispatch order");
                break;
            default: throw new InvalidDataException("Unknown observation " + kind);
        }
    }

    static void Main(string[] args)
    {
        var counts = new SortedDictionary<string,int>();
        foreach (string line in File.ReadLines(args.Single()))
        {
            try
            {
                using var row = JsonDocument.Parse(line);
                var values = row.RootElement.EnumerateArray().ToArray();
                string kind = values[0].GetString();
                Replay(kind, values.Skip(1).Select(x => x.GetInt32()).ToArray());
                counts[kind] = counts.GetValueOrDefault(kind) + 1;
            }
            catch (Exception ex) { throw new InvalidOperationException("TLC observation " + line, ex); }
        }
        if (counts.ContainsKey("archive")) FileFormatProbe.EmbeddedMotion();
        if (counts.ContainsKey("package")) FileFormatProbe.SavedPrefab();
        Console.WriteLine($"C# replay passed {counts.Values.Sum()} observations ({string.Join(", ", counts.Select(k => $"{k.Key}={k.Value}"))})");
    }
}
