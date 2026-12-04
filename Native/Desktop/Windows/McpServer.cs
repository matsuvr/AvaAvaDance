using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AvaAvaDance.Desktop;

internal sealed class McpServer
{
    const string Protocol = "2025-11-25";
    const string Instructions = "Use ava_state for current status, ava_commands for menus, ava_ui for controls. " +
        "File operations accept absolute paths on the app's machine. Read the returned status and dialog, " +
        "and poll after imports/exports. Use ava_native_ui for separate extension windows. " +
        "For motion editing, call ava_motion_context, ava_motion_compile, ava_motion_preview, then ava_motion_apply.";
    static readonly string[] SupportedProtocols = [Protocol, "2025-06-18", "2025-03-26", "2024-11-05"];
    static readonly JsonElement EmptyObject = JsonSerializer.SerializeToElement(new { });
    static readonly JsonElement Tools = ReadCatalog();
    static readonly Dictionary<string, JsonElement> Schemas = Tools.EnumerateArray().ToDictionary(
        tool => tool.GetProperty("name").GetString()!, tool => tool.GetProperty("inputSchema"), StringComparer.Ordinal);

    readonly StreamWriter output;
    readonly McpBridge bridge = new();
    readonly ConcurrentDictionary<string, CancellationTokenSource> requests = new();

    McpServer(StreamWriter output) => this.output = output;

    static JsonElement ReadCatalog()
    {
        var assembly = typeof(McpServer).Assembly;
        using var resource = assembly.GetManifestResourceStream("McpTools.json")
            ?? throw new InvalidOperationException("The MCP tool catalog is missing from AvaAvaDance.exe.");
        using var catalog = JsonDocument.Parse(resource);
        return catalog.RootElement.Clone();
    }

    internal static int Run()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINDIR")))
            Environment.SetEnvironmentVariable("WINDIR", Environment.GetFolderPath(Environment.SpecialFolder.Windows));

        var utf8 = new UTF8Encoding(false);
        using var input = new StreamReader(Console.OpenStandardInput(), utf8, detectEncodingFromByteOrderMarks: false);
        using var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { NewLine = "\n", AutoFlush = true };
        try
        {
            var server = new McpServer(output);
            while (input.ReadLine() is { } line)
                server.Read(line);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"AvaAvaDance MCP: {error.Message}");
            return 1;
        }
    }

    void Read(string line)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(line); }
        catch (JsonException) { Error(null, -32700, "Parse error"); return; }
        using (document)
        {
            var request = document.RootElement;
            if (request.ValueKind != JsonValueKind.Object ||
                !request.TryGetProperty("jsonrpc", out var version) || !IsString(version, "2.0") ||
                !request.TryGetProperty("method", out var method) || method.ValueKind != JsonValueKind.String)
            {
                Error(null, -32600, "Invalid Request");
                return;
            }

            bool hasId = request.TryGetProperty("id", out var id);
            var parameters = request.TryGetProperty("params", out var supplied) ? supplied : EmptyObject;
            if (!hasId)
            {
                if (IsString(method, "notifications/cancelled") && parameters.ValueKind == JsonValueKind.Object &&
                    parameters.TryGetProperty("requestId", out var cancelledId) &&
                    requests.TryGetValue(RequestKey(cancelledId), out var pending))
                {
                    try { pending.Cancel(); }
                    catch (ObjectDisposedException) { }
                }
                return;
            }
            if (id.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
            {
                Error(null, -32600, "Invalid request ID");
                return;
            }
            if (parameters.ValueKind != JsonValueKind.Object)
            {
                Error(id, -32602, "Request params must be a JSON object.");
                return;
            }
            switch (method.GetString())
            {
                case "initialize":
                    Initialize(id, parameters);
                    break;
                case "ping":
                    Reply(id, EmptyObject);
                    break;
                case "tools/list":
                    Reply(id, new { tools = Tools });
                    break;
                case "tools/call":
                    StartTool(id.Clone(), parameters.Clone());
                    break;
                case "prompts/list":
                    Reply(id, new { prompts = Array.Empty<object>() });
                    break;
                case "resources/list":
                    Reply(id, new { resources = Array.Empty<object>() });
                    break;
                case "resources/templates/list":
                    Reply(id, new { resourceTemplates = Array.Empty<object>() });
                    break;
                default:
                    Error(id, -32601, "Method not found");
                    break;
            }
        }
    }

    void Initialize(JsonElement id, JsonElement parameters)
    {
        if (!parameters.TryGetProperty("protocolVersion", out var requested) || requested.ValueKind != JsonValueKind.String)
        {
            Error(id, -32602, "Provide a protocolVersion string.");
            return;
        }
        string version = requested.GetString()!;
        Reply(id, new
        {
            protocolVersion = SupportedProtocols.Contains(version, StringComparer.Ordinal) ? version : Protocol,
            capabilities = new { tools = new { listChanged = false } },
            serverInfo = new { name = "AvaAvaDance", version = typeof(McpServer).Assembly.GetName().Version!.ToString() },
            instructions = Instructions
        });
    }

    void StartTool(JsonElement id, JsonElement parameters)
    {
        if (!parameters.TryGetProperty("name", out var suppliedName) || suppliedName.ValueKind != JsonValueKind.String)
        {
            Error(id, -32602, "Provide a tool name.");
            return;
        }

        string name = suppliedName.GetString()!;
        string key = RequestKey(id);
        var cancellation = new CancellationTokenSource();
        if (!requests.TryAdd(key, cancellation))
        {
            cancellation.Dispose();
            Error(id, -32600, "A request with this ID is already running.");
            return;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                object result;
                try
                {
                    var raw = parameters.TryGetProperty("arguments", out var args) ? args : EmptyObject;
                    var input = ReadArguments(name, raw);
                    cancellation.Token.ThrowIfCancellationRequested();
                    result = await InvokeAsync(name, input, cancellation.Token);
                }
                catch (Exception error) when (!cancellation.IsCancellationRequested)
                {
                    result = ToolError(name, error);
                }
                if (!cancellation.IsCancellationRequested)
                    Reply(id, result);
            }
            catch (Exception) when (cancellation.IsCancellationRequested) { }
            catch (Exception error) when (error is IOException or ObjectDisposedException) { }
            finally
            {
                requests.TryRemove(key, out _);
                cancellation.Dispose();
            }
        });
    }

    async Task<object> InvokeAsync(string name, JsonObject args, CancellationToken cancellation)
    {
        switch (name)
        {
            case "ava_instances": return Structured(await bridge.ListAsync(cancellation));
            case "ava_connect": return Structured(await bridge.ConnectAsync(args["pid"]!.GetValue<int>(), cancellation));
            case "ava_launch": return Structured(await bridge.LaunchAsync(cancellation));
        }
        var endpoint = await bridge.SelectedAsync(cancellation);
        if (endpoint.Hosted)
            return await McpApplicationHost.ForwardAsync(endpoint, name, args, cancellation);
        return await ExecuteAsync(endpoint, name, args, cancellation);
    }

    internal static JsonObject ReadArguments(string name, JsonElement raw)
    {
        if (!Schemas.TryGetValue(name, out var schema))
            throw new ArgumentException("Unknown tool.");
        var args = McpArguments.Read(raw, schema);
        if (name == "ava_transport" && args["action"]!.GetValue<string>() == "seek" && args["frame"] == null)
            throw new ArgumentException("Seek requires frame.");
        return args;
    }

    internal static async Task<object> ExecuteAsync(McpBridge.Endpoint endpoint, string name, JsonObject args,
        CancellationToken cancellation)
    {
        var tool = name["ava_".Length..];
        switch (tool)
        {
            case "native_ui":
            case "native_control":
            case "native_input":
            case "native_image":
                return Native(tool, await McpBridge.NativeTargetAsync(endpoint, cancellation), args, cancellation);
            case "motion_compile":
                OmitNullProperties(args["motion"]!);
                break;
        }

        var result = await McpBridge.CallAsync(endpoint, tool, args, cancellation);
        return tool switch
        {
            "preview" => Content(Image(result.GetString()!)),
            "motion_preview" => MotionPreview(result),
            "state" when result.ValueKind == JsonValueKind.Array => Structured(new { items = result }),
            "state" when result.ValueKind != JsonValueKind.Object => Structured(new { value = result }),
            _ => Structured(result)
        };
    }

    static object Native(string tool, int pid, JsonObject args, CancellationToken cancellation)
    {
        long? window = args["window"]?.GetValue<long>();
        return tool switch
        {
            "native_ui" => Structured(McpNative.Inspect(pid, window, args["offset"]!.GetValue<int>(), args["limit"]!.GetValue<int>())),
            "native_control" => Structured(McpNative.Operate(pid, window!.Value, args["control"]!.GetValue<string>(),
                args["action"]!.GetValue<string>(), args["value"]!.GetValue<string>(), args["x"]?.GetValue<int>(), args["y"]?.GetValue<int>())),
            "native_input" => Structured(McpNative.Input(pid, window!.Value, args["control"]!.GetValue<string>(),
                args["kind"]!.GetValue<string>(), args["x"]!.GetValue<int>(), args["y"]!.GetValue<int>(), args["button"]!.GetValue<string>(),
                args["wheel"]!.GetValue<int>(), args["virtual_key"]!.GetValue<int>(), args["text"]!.GetValue<string>(),
                args["ctrl"]!.GetValue<bool>(), args["shift"]!.GetValue<bool>())),
            "native_image" => Content(Image(McpNative.Picture(pid, window!.Value, cancellation))),
            _ => throw new ArgumentException("Unknown native tool.")
        };
    }

    static object MotionPreview(JsonElement result)
    {
        if (!result.TryGetProperty("png", out var png))
            return Structured(result);

        var payload = JsonNode.Parse(result.GetRawText())!.AsObject();
        payload.Remove("png");
        var content = new List<object> { Text(payload.ToJsonString()) };
        var pictures = png.EnumerateArray().Select(picture => picture.GetString()!).ToArray();
        if (pictures.Length > 0)
        {
            content.AddRange(pictures.Select(Image));
            int[] frames = result.GetProperty("frames").EnumerateArray().Select(frame => frame.GetProperty("frame").GetInt32()).ToArray();
            content.Add(Image(McpImages.ContactSheet(frames, pictures)));
        }
        return Content(content.ToArray());
    }

    static void OmitNullProperties(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            foreach (var (name, value) in obj.ToArray())
                if (value == null) obj.Remove(name);
                else OmitNullProperties(value);
        }
        else if (node is JsonArray array)
            foreach (var value in array)
                if (value != null) OmitNullProperties(value);
    }

    static bool IsString(JsonElement value, string expected) => value.ValueKind == JsonValueKind.String && value.ValueEquals(expected);
    static string RequestKey(JsonElement id) => id.ValueKind == JsonValueKind.String ? "s:" + id.GetString() : id.GetRawText();
    static object Structured(object value) => Content(Text(JsonSerializer.Serialize(value)));
    static object Text(string text) => new { type = "text", text };
    static object Image(string data) => new { type = "image", mimeType = "image/png", data };
    static object Content(params object[] content) => new { content, isError = false };

    internal static object ToolError(string name, Exception error)
    {
        string detail = error.Message;
        var cause = error.GetBaseException();
        if (cause != error && detail != cause.Message && !detail.Contains(cause.Message, StringComparison.Ordinal))
            detail += " " + cause.Message;
        return new { content = new[] { Text($"Error executing tool {name}: {detail}") }, isError = true };
    }

    void Reply(JsonElement id, object result) => Write(new { jsonrpc = "2.0", id, result });
    void Error(JsonElement? id, int code, string message) => Write(new { jsonrpc = "2.0", id, error = new { code, message } });

    void Write(object response)
    {
        string line = JsonSerializer.Serialize(response);
        lock (output) output.WriteLine(line);
    }
}
