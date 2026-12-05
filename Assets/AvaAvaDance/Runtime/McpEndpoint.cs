using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AvaAvaDance
{
    internal sealed class McpEndpoint : IDisposable
    {
        sealed class Call
        {
            internal JObject Request;
            internal readonly TaskCompletionSource<JToken> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal int StartedOrExpired;
        }

        readonly Func<JObject, Task<JToken>> dispatch;
        readonly Func<int, string, bool> configureHost;
        readonly ConcurrentQueue<Call> pending = new();
        readonly HashSet<TcpClient> clients = new();
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        readonly SemaphoreSlim dispatchSlot;
        readonly byte[] secret = CreateSecret();
        readonly string descriptor;
        readonly uint pid;
        volatile bool stopped;
        internal bool HasPending => !pending.IsEmpty || dispatchSlot.CurrentCount == 0;

        static byte[] CreateSecret()
        {
            using var random = RandomNumberGenerator.Create();
            var bytes = new byte[32];
            random.GetBytes(bytes);
            return Encoding.ASCII.GetBytes(BitConverter.ToString(bytes).Replace("-", ""));
        }

        internal McpEndpoint(uint pid, string appPath, Func<JObject, Task<JToken>> dispatch,
            Func<int, string, bool> configureHost, SemaphoreSlim dispatchSlot)
        {
            this.pid = pid;
            this.dispatch = dispatch;
            this.configureHost = configureHost;
            this.dispatchSlot = dispatchSlot;
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AvaAvaDance", "Mcp");
            Directory.CreateDirectory(folder);
            descriptor = Path.Combine(folder, pid + "-" + Guid.NewGuid().ToString("N") + ".json");
            listener.Start(8);
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                string token = Encoding.ASCII.GetString(secret);
                if (!configureHost(port, token))
                    throw new InvalidOperationException("Could not start the desktop MCP server.");
                string escapedPath = EscapeJson(appPath);
                string payload = "{\"protocol\":1,\"pid\":" + pid + ",\"editor\":false,\"appPath\":\"" + escapedPath +
                    "\",\"token\":\"" + token + "\",\"port\":" + port + ",\"hosted\":true}";
                File.WriteAllText(descriptor + ".tmp", payload);
                File.Move(descriptor + ".tmp", descriptor);
                _ = Task.Run(Accept);
            }
            catch
            {
                configureHost(0, null);
                listener.Stop();
                File.Delete(descriptor + ".tmp");
                throw;
            }
        }

        static string EscapeJson(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            var sb = new StringBuilder(value.Length + 8);
            foreach (char c in value)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        async Task Accept()
        {
            try
            {
                while (!stopped)
                {
                    var client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    lock (clients)
                    {
                        if (stopped || clients.Count >= 16) { client.Close(); continue; }
                        clients.Add(client);
                    }
                    _ = Task.Run(() => Serve(client));
                }
            }
            catch (ObjectDisposedException) when (stopped) { }
            catch (SocketException) when (stopped) { }
        }

        void Serve(TcpClient client)
        {
            try
            {
                client.ReceiveTimeout = client.SendTimeout = 5000;
                using var stream = client.GetStream();
                using var reader = new BinaryReader(stream, Encoding.UTF8, true);
                if (!CryptographicOperations.FixedTimeEquals(reader.ReadBytes(secret.Length), secret)) return;
                int size = reader.ReadInt32();
                if (size <= 0 || size > 4 * 1024 * 1024) return;
                byte[] bytes = reader.ReadBytes(size);
                if (bytes.Length != size) return;
                JObject reply;
                try
                {
                    var request = JObject.Parse(Encoding.UTF8.GetString(bytes));
                    JToken value;
                    if ((string)request["tool"] == "identify") value = new JObject { ["pid"] = pid };
                    else
                    {
                        var call = new Call { Request = request };
                        lock (clients)
                        {
                            if (stopped) return;
                            pending.Enqueue(call);
                        }
                        if (Task.WaitAny(new Task[] { call.Reply.Task }, 10000) < 0 &&
                            Interlocked.CompareExchange(ref call.StartedOrExpired, 1, 0) == 0)
                            throw new TimeoutException("Unity is busy or paused. Check native windows and resume the player.");
                        value = call.Reply.Task.GetAwaiter().GetResult();
                    }
                    reply = new JObject { ["result"] = value };
                }
                catch (Exception ex) { reply = new JObject { ["error"] = ex.Message }; }
                bytes = Encoding.UTF8.GetBytes(reply.ToString(Formatting.None));
                if (bytes.Length > 16 * 1024 * 1024)
                    bytes = Encoding.UTF8.GetBytes("{\"error\":\"Result exceeds 16 MiB. Use a smaller section or page.\"}");
                using var writer = new BinaryWriter(stream);
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (SocketException) { }
            finally { lock (clients) clients.Remove(client); client.Close(); }
        }

        internal async void Pump()
        {
            if (stopped || pending.IsEmpty || !dispatchSlot.Wait(0)) return;
            try
            {
                while (pending.TryDequeue(out var call))
                {
                    if (Interlocked.Exchange(ref call.StartedOrExpired, 1) != 0) continue;
                    try { call.Reply.TrySetResult(await dispatch(call.Request)); }
                    catch (Exception ex) { call.Reply.TrySetException(ex); }
                    break;
                }
            }
            finally { dispatchSlot.Release(); }
        }

        public void Dispose()
        {
            stopped = true;
            configureHost(0, null);
            listener.Stop();
            lock (clients) foreach (var client in clients) client.Close();
            while (pending.TryDequeue(out var call)) call.Reply.TrySetCanceled();
            File.Delete(descriptor);
        }
    }
}
