using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AvaAvaDance.Desktop;

internal sealed class McpApplicationHost : IDisposable
{
    const int RequestLimit = 5 * 1024 * 1024;
    const int ReplyLimit = 48 * 1024 * 1024;
    const int MaximumClients = 16;
    const PipeOptions LocalPipe = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
    static readonly JsonSerializerOptions WireJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    readonly McpBridge.Endpoint endpoint;
    readonly CancellationTokenSource shutdown = new();
    readonly Task accepting;
    int disposed;

    internal McpApplicationHost(int port, string token)
    {
        endpoint = new McpBridge.Endpoint(1, Environment.ProcessId, false, "", token, port, Hosted: true);
        var listening = Listen();
        accepting = Task.Run(() => AcceptAsync(listening, shutdown.Token));
    }

    internal static async Task<JsonElement> ForwardAsync(McpBridge.Endpoint endpoint, string name, JsonObject arguments,
        CancellationToken cancellation)
    {
        byte[] request = JsonSerializer.SerializeToUtf8Bytes(new { name, arguments }, WireJson);
        if (request.Length > RequestLimit)
            throw new ArgumentException("Request exceeds the MCP transport limit. Split the edit into smaller batches.");

        using var pipe = new NamedPipeClientStream(".", endpoint.PipeName, PipeDirection.InOut, LocalPipe,
            System.Security.Principal.TokenImpersonationLevel.Identification);
        using var replyTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        replyTimeout.CancelAfter(TimeSpan.FromSeconds(70));
        try
        {
            await pipe.ConnectAsync(2000, replyTimeout.Token);
            await WriteAsync(pipe, request, replyTimeout.Token);
            using var document = await ReadAsync(pipe, ReplyLimit, replyTimeout.Token);
            return document.RootElement.Clone();
        }
        catch (Exception error) when (!cancellation.IsCancellationRequested &&
                                      error is IOException or TimeoutException or OperationCanceledException)
        {
            throw new IOException($"MCP connection to AvaAvaDance PID {endpoint.Pid} interrupted. Check ava_instances and ava_connect. " +
                "Inspect state before repeating an edit.", error);
        }
    }

    NamedPipeServerStream Listen() => new(endpoint.PipeName, PipeDirection.InOut, MaximumClients,
        PipeTransmissionMode.Byte, LocalPipe);

    async Task AcceptAsync(NamedPipeServerStream first, CancellationToken stopping)
    {
        var slots = new SemaphoreSlim(MaximumClients - 1, MaximumClients);
        NamedPipeServerStream? listening = first;
        try
        {
            while (true)
            {
                await listening.WaitForConnectionAsync(stopping);
                _ = ServeAsync(listening, slots, stopping);
                listening = null;
                await slots.WaitAsync(stopping);
                listening = Listen();
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        catch (IOException error) { Console.Error.WriteLine($"AvaAvaDance MCP: {error.Message}"); }
        finally { listening?.Dispose(); }
    }

    async Task ServeAsync(NamedPipeServerStream pipe, SemaphoreSlim slots, CancellationToken stopping)
    {
        try
        {
            using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            readTimeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var request = await ReadAsync(pipe, RequestLimit, readTimeout.Token);
            var message = request.RootElement;
            string name = message.GetProperty("name").GetString() ?? throw new JsonException("Missing tool name.");
            stopping.ThrowIfCancellationRequested();
            using var operation = new CancellationTokenSource(TimeSpan.FromSeconds(65));
            object result;
            try
            {
                var arguments = McpServer.ReadArguments(name, message.GetProperty("arguments"));
                result = await McpServer.ExecuteAsync(endpoint, name, arguments, operation.Token);
            }
            catch (Exception error)
            {
                result = McpServer.ToolError(name, error);
            }
            var reply = JsonSerializer.SerializeToUtf8Bytes(result, WireJson);
            if (reply.Length > ReplyLimit)
                reply = JsonSerializer.SerializeToUtf8Bytes(
                    McpServer.ToolError(name, new IOException("MCP reply is too large. Ask for fewer preview frames.")), WireJson);
            using var writeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await WriteAsync(pipe, reply, writeTimeout.Token);
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidOperationException or
                                            KeyNotFoundException or OperationCanceledException) { }
        finally
        {
            pipe.Dispose();
            slots.Release();
        }
    }

    static async Task<JsonDocument> ReadAsync(PipeStream pipe, int limit, CancellationToken cancellation)
    {
        byte[] header = new byte[4];
        await pipe.ReadExactlyAsync(header, cancellation);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > limit)
            throw new IOException("Invalid MCP frame size.");
        byte[] body = new byte[length];
        await pipe.ReadExactlyAsync(body, cancellation);
        return JsonDocument.Parse(body);
    }

    static async Task WriteAsync(PipeStream pipe, byte[] body, CancellationToken cancellation)
    {
        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        await pipe.WriteAsync(header, cancellation);
        await pipe.WriteAsync(body, cancellation);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        shutdown.Cancel();
        _ = accepting.ContinueWith(_ => shutdown.Dispose(), TaskScheduler.Default);
    }
}
