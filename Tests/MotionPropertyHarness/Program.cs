#nullable enable

using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using FsCheck;
using FsCheck.Fluent;
using Microsoft.FSharp.Core;

try
{
    var checks = new Dictionary<string, Action<int[]>>();
    using var player = args.Length == 0 ? null : new PropertyPlayer(args[0], args[1], args[2]);
    if (player == null)
    {
        checks.Add("project-resources", DataProperties.ProjectResources);
        checks.Add("retarget", DataProperties.Retarget);
    }
    else
    {
        foreach (string name in new[] { "key-order", "endpoints", "interpolation", "unit-rotation", "history", "paste",
            "motion-round-trip", "project-round-trip", "rig-hierarchy" })
            checks.Add(name, values => player.Check(name, values));
    }

    string? selected = Environment.GetEnvironmentVariable("AVA_PROPERTY_NAME");
    string? input = Environment.GetEnvironmentVariable("AVA_PROPERTY_INPUT");
    string? replay = Environment.GetEnvironmentVariable("AVA_PROPERTY_REPLAY");
    int count = int.Parse(Environment.GetEnvironmentVariable("AVA_PROPERTY_CASES") ?? "300");
    if (count < 1 || (input != null || replay != null) && selected == null || input != null && replay != null)
        throw new ArgumentException("Set a positive case count and select one property for each replay.");
    if (selected != null && !checks.ContainsKey(selected))
        throw new ArgumentException($"Unknown property {selected}; choose from {string.Join(", ", checks.Keys)}.");

    var config = Config.QuickThrowOnFailure.WithMaxTest(count).WithEndSize(32);
    if (replay != null)
    {
        string[] parts = replay.Split(',');
        if (parts.Length != 3) throw new ArgumentException("Replay requires seed,gamma,size from the last FsCheck step.");
        config = config.WithReplay(FSharpOption<Replay>.Some(new Replay(
            new Rnd(ulong.Parse(parts[0]), ulong.Parse(parts[1])), FSharpOption<int>.Some(int.Parse(parts[2])))));
    }

    foreach (var (name, test) in checks)
    {
        if (selected != null && name != selected) continue;
        Console.WriteLine($"Property {name}");
        if (input != null)
        {
            test(JsonSerializer.Deserialize<int[]>(input) ?? throw new ArgumentException("Replay input must be a JSON integer array."));
            Console.WriteLine("Replay passed.");
        }
        else Check.One(name, config, Prop.ForAll<int[]>(test));
    }
    player?.Finish();
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}

sealed class PropertyPlayer : IDisposable
{
    readonly NamedPipeServerStream pipe;
    readonly Process process;
    readonly StreamReader reader;
    readonly StreamWriter writer;

    internal PropertyPlayer(string executable, string package, string output)
    {
        string name = "AvaMotionProperties-" + Guid.NewGuid().ToString("N");
        pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var start = new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)! };
        foreach (string arg in new[] { "-batchmode", "-logFile", Path.Combine(output, "player.log"),
            "-avaSmokeOutput", output, "-avaSmokePackage", package, "-avaMotionPropertySmoke", name })
            start.ArgumentList.Add(arg);

        try
        {
            process = Process.Start(start) ?? throw new IOException("Unable to start the Unity Player.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var connected = pipe.WaitForConnectionAsync(timeout.Token);
            Task.WhenAny(connected, process.WaitForExitAsync(timeout.Token)).GetAwaiter().GetResult();
            if (process.HasExited) throw new IOException($"Unity Player exited with code {process.ExitCode} before connecting. See player.log.");
            connected.GetAwaiter().GetResult();
            reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Check(string name, int[] values)
    {
        writer.WriteLine(JsonSerializer.Serialize(new { name, values }));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        string? result = reader.ReadLineAsync(timeout.Token).AsTask().GetAwaiter().GetResult();
        if (result == null) throw new IOException("Unity Player closed the property pipe. See player.log.");
        if (result.Length != 0) throw new InvalidOperationException(JsonSerializer.Deserialize<string>(result));
    }

    internal void Finish()
    {
        writer.WriteLine("");
        if (!process.WaitForExit(30_000) || process.ExitCode != 0)
            throw new IOException("Unity Player did not complete the property smoke. See player.log.");
    }

    public void Dispose()
    {
        try
        {
            if (process is { HasExited: false })
            {
                try { writer?.WriteLine("abort"); }
                catch (IOException) { }
                if (!process.WaitForExit(3_000)) process.Kill(entireProcessTree: true);
            }
        }
        finally
        {
            pipe.Dispose();
            reader?.Dispose();
            process?.Dispose();
        }
    }
}
