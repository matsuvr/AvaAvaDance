using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AvaAvaDance.Desktop;

internal sealed class McpBridge
{
    const int RequestLimit = 4 * 1024 * 1024;
    const int ReplyLimit = 16 * 1024 * 1024;
    static readonly JsonSerializerOptions WireJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal sealed record Endpoint(int Protocol, int Pid, bool Editor, string AppPath, string Token, int Port, bool Hosted)
    {
        internal object Info => new { pid = Pid, editor = false, appPath = AppPath };
        internal string PipeName => "AvaAvaDance.Mcp." + Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(Token)));
    }

    Endpoint? selected;

    internal async Task<object> ListAsync(CancellationToken cancellation) =>
        new { instances = (await DiscoverAsync(null, cancellation)).Select(item => item.Info).ToArray() };

    internal async Task<object> ConnectAsync(int pid, CancellationToken cancellation)
    {
        var endpoint = (await DiscoverAsync(pid, cancellation)).FirstOrDefault()
            ?? throw new InvalidOperationException("No live AvaAvaDance instance with that PID.");
        Volatile.Write(ref selected, endpoint);
        return endpoint.Info;
    }

    internal async Task<object> LaunchAsync(CancellationToken cancellation)
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate AvaAvaDance.exe.");
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false
        };
        foreach (string key in start.Environment.Keys.ToArray())
            if (key.StartsWith("AVA_DESKTOP_", StringComparison.OrdinalIgnoreCase)) start.Environment.Remove(key);
        using var player = Process.Start(start) ?? throw new InvalidOperationException("Could not start AvaAvaDance.");
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(45))
        {
            var endpoint = (await DiscoverAsync(player.Id, cancellation)).FirstOrDefault();
            if (endpoint != null)
            {
                Volatile.Write(ref selected, endpoint);
                return endpoint.Info;
            }
            if (player.HasExited)
                throw new InvalidOperationException($"Player exited with code {player.ExitCode}.");
            await Task.Delay(250, cancellation);
        }
        throw new TimeoutException($"Player {player.Id} has not published its endpoint. Check ava_instances before launching again.");
    }

    internal static async Task<JsonElement> CallAsync(Endpoint endpoint, string tool, JsonObject args, CancellationToken cancellation)
    {
        try { return await RequestAsync(endpoint, tool, args, TimeSpan.FromSeconds(55), cancellation); }
        catch (Exception error) when (error is IOException or SocketException or TimeoutException)
        {
            throw new IOException($"Connection to AvaAvaDance PID {endpoint.Pid} interrupted. Check ava_instances, then ava_connect. " +
                $"Inspect state before repeating an edit. {error.Message}", error);
        }
    }

    internal static async Task<int> NativeTargetAsync(Endpoint endpoint, CancellationToken cancellation)
    {
        await ConfirmAsync(endpoint, TimeSpan.FromSeconds(2), cancellation);
        return endpoint.Pid;
    }

    internal async Task<Endpoint> SelectedAsync(CancellationToken cancellation)
    {
        if (Volatile.Read(ref selected) is { } current)
            return current;
        var live = await DiscoverAsync(null, cancellation);
        if (Volatile.Read(ref selected) is { } connected)
            return connected;
        if (live.Length == 0)
            throw new InvalidOperationException("Open AvaAvaDance and enable MCP in Preferences, or start the app with ava_launch.");
        if (live.Length != 1)
            throw new InvalidOperationException("Several instances are open. Use ava_instances and ava_connect(pid).");
        return Interlocked.CompareExchange(ref selected, live[0], null) ?? live[0];
    }

    static string[] EndpointFiles(string folder, string pattern)
    {
        try { return Directory.GetFiles(folder, pattern); }
        catch (DirectoryNotFoundException) { return []; }
    }

    static async Task<Endpoint[]> DiscoverAsync(int? pid, CancellationToken cancellation)
    {
        string pattern = pid.HasValue ? $"{pid.Value}-*.json" : "*.json";
        string[] files = [.. EndpointFiles(DesktopPaths.McpDirectory, pattern),
                          .. EndpointFiles(DesktopPaths.LegacyMcpDirectory, pattern)];

        var endpoints = new Endpoint?[files.Length];
        var options = new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancellation };
        await Parallel.ForEachAsync(Enumerable.Range(0, files.Length), options, async (index, token) =>
        {
            try
            {
                var json = await File.ReadAllTextAsync(files[index], token);
                var endpoint = JsonSerializer.Deserialize<Endpoint>(json, WireJson);
                if (endpoint is { Protocol: 1, Editor: false, Pid: > 0, Port: > 0 and <= 65535, Token.Length: 64, AppPath: not null } &&
                    endpoint.Token.All(char.IsAsciiHexDigit) && (!pid.HasValue || pid.Value == endpoint.Pid))
                {
                    await ConfirmAsync(endpoint, TimeSpan.FromMilliseconds(600), token);
                    endpoints[index] = endpoint;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
                                                SocketException or TimeoutException or InvalidOperationException or KeyNotFoundException) { }
        });
        return endpoints.OfType<Endpoint>().DistinctBy(endpoint => endpoint.Pid).ToArray();
    }

    static async Task ConfirmAsync(Endpoint endpoint, TimeSpan timeout, CancellationToken cancellation)
    {
        var reply = await RequestAsync(endpoint, "identify", new JsonObject(), timeout, cancellation);
        if (reply.GetProperty("pid").GetInt32() != endpoint.Pid)
            throw new InvalidOperationException("AvaAvaDance endpoint belongs to a different process.");
    }

    static async Task<JsonElement> RequestAsync(Endpoint endpoint, string tool, JsonObject args, TimeSpan timeout,
        CancellationToken cancellation)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new { tool, args }, WireJson);
        if (payload.Length > RequestLimit)
            throw new ArgumentException("Request exceeds 4 MiB. Split the edit into smaller batches.");

        byte[] header = new byte[68];
        Encoding.ASCII.GetBytes(endpoint.Token, header);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(64), payload.Length);

        using var client = new TcpClient(AddressFamily.InterNetwork);
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        connection.CancelAfter(timeout < TimeSpan.FromSeconds(2) ? timeout : TimeSpan.FromSeconds(2));
        try { await client.ConnectAsync(IPAddress.Loopback, endpoint.Port, connection.Token); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException("Timed out connecting to the local app.");
        }

        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        operation.CancelAfter(timeout);
        using var stream = client.GetStream();
        var sizeBytes = new byte[4];
        byte[] reply;
        try
        {
            await stream.WriteAsync(header, operation.Token);
            await stream.WriteAsync(payload, operation.Token);
            await stream.ReadExactlyAsync(sizeBytes, operation.Token);
            int size = BinaryPrimitives.ReadInt32LittleEndian(sizeBytes);
            if (size <= 0 || size > ReplyLimit)
                throw new IOException("Reply exceeds the bridge limit or is empty.");
            reply = new byte[size];
            await stream.ReadExactlyAsync(reply, operation.Token);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException("Timed out waiting for the local app reply.");
        }

        using var document = JsonDocument.Parse(reply);
        if (document.RootElement.TryGetProperty("error", out var error))
            throw new InvalidOperationException(error.GetString());
        return document.RootElement.GetProperty("result").Clone();
    }
}
