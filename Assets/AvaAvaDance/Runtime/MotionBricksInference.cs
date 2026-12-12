using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ML.OnnxRuntime;
using Unity.Mathematics;

namespace AvaAvaDance.Inbetween
{
    internal sealed class MotionBricksInference : IDisposable
    {
        const string ModelUrl = "https://media.githubusercontent.com/media/NVlabs/motionbricks/54fc563aeaaf819a753d72cc9fdc6713989cdd43/motionbricks/assets/onnx/soma/";
        const string FullHash = "856419DC72AEB14E591EEBF4DD0EA05734A2506DDB00BCD39DD6DAC2AD60F4FB";
        const string HalfHash = "6C9F78E23DECBDA8E1CFD1B0CC96980EA4B24B3CA2C808D03B058F48F82FC9EF";
        const string DirectMlFullHash = "9DDA2C33FC498D218B461FC8D187F99E13B9F6F944E6DE8D0B2CB600F8B34671";
        const string DirectMlHalfHash = "41E0BA9EE5B8344114268E5EEBFB04566942AC41F6322D609A7D0A6198D5B393";
        static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };

        readonly SemaphoreSlim gate = new SemaphoreSlim(1);
        readonly string cache;
        MotionBricks engine;
        string provider;
        bool? halfRequest;
        bool cpuRequest;
        int disposed;

        internal MotionBricksInference(string cache) => this.cache = cache;

        internal async Task Generate(MotionBricksRange range, bool? half, bool cpuOnly,
            Action<string, float> progress, CancellationToken token)
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (disposed != 0) throw new ObjectDisposedException(nameof(MotionBricksInference));
                if (engine == null || halfRequest != half || cpuRequest != cpuOnly)
                {
                    Release();
                    OrtEnv.Instance().DisableTelemetryEvents();
                    halfRequest = half;
                    cpuRequest = cpuOnly;
                    if (!cpuOnly)
                    {
                        bool preferHalf = half ?? (CachedModel(true) || !CachedModel(false));
                        await OpenAccelerated(preferHalf, progress, token).ConfigureAwait(false);
                        if (preferHalf && engine == null)
                            await OpenAccelerated(false, progress, token).ConfigureAwait(false);
                    }
                    if (engine == null)
                        await OpenCpu(progress, token).ConfigureAwait(false);
                }
                try
                {
                    range.Generate(engine, provider, progress, token);
                }
                catch (OnnxRuntimeException) when (provider != "CPU")
                {
                    Release();
                    await OpenCpu(progress, token).ConfigureAwait(false);
                    range.Generate(engine, provider, progress, token);
                }
            }
            finally
            {
                gate.Release();
            }
        }

        async Task OpenAccelerated(bool half, Action<string, float> progress, CancellationToken token)
        {
            try
            {
                var env = OrtEnv.Instance();
                var available = env.GetAvailableProviders();
                bool directMl = Array.IndexOf(available, "DmlExecutionProvider") >= 0;
                bool coreMl = Array.IndexOf(available, "CoreMLExecutionProvider") >= 0;
                if (!directMl && !coreMl) return;
                using var options = new SessionOptions { LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
                string model;
                if (directMl)
                {
                    InferenceGpu.ConfigureDirectMl(options);
                    model = await DirectMlPath(half, progress, token).ConfigureAwait(false);
                }
                else
                {
                    model = await ModelPath(half, progress, token).ConfigureAwait(false);
                    options.AppendExecutionProvider_CoreML();
                }
                progress("load", 0);
                engine = new MotionBricks(model, options);
                provider = directMl ? "DirectML" : "CoreML";
            }
            catch (Exception ex) when (ex is OnnxRuntimeException || ex is NotSupportedException ||
                ex is EntryPointNotFoundException || ex is DllNotFoundException || ex is IOException || ex is HttpRequestException ||
                (ex is OperationCanceledException && !token.IsCancellationRequested))
            {
                Release();
            }
        }

        async Task OpenCpu(Action<string, float> progress, CancellationToken token)
        {
            var model = await ModelPath(false, progress, token).ConfigureAwait(false);
            progress("load", 0);
            using var options = new SessionOptions();
            options.IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount / 2);
            engine = new MotionBricks(model, options);
            provider = "CPU";
        }

        bool CachedModel(bool half) => File.Exists(Path.Combine(cache, ModelFile(half))) ||
            File.Exists(Path.Combine(cache, Path.ChangeExtension(ModelFile(half), ".directml.onnx")));

        static string ModelFile(bool half) => half ? "mmm_v6_soma_fp16.onnx" : "mmm_v6_soma_fp32.onnx";

        async Task<string> ModelPath(bool half, Action<string, float> progress, CancellationToken token)
        {
            string file = ModelFile(half);
            string expected = half ? HalfHash : FullHash;
            long size = half ? 380327058 : 757864273;
            string destination = Path.Combine(cache, file);
            if (HasModel(destination, size, expected, token)) return destination;
            Directory.CreateDirectory(cache);
            string partial = destination + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                progress("download", 0);
                using var response = await Client.GetAsync(ModelUrl + file, HttpCompletionOption.ResponseHeadersRead, token)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                using (var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    128 * 1024, FileOptions.Asynchronous))
                {
                    var buffer = new byte[128 * 1024];
                    long total = 0;
                    int count;
                    while ((count = await source.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) != 0)
                    {
                        total += count;
                        if (total > size) throw new InvalidDataException("MotionBricks model size differs from the published size.");
                        await output.WriteAsync(buffer, 0, count, token).ConfigureAwait(false);
                        progress("download", (float)total / size);
                    }
                }
                token.ThrowIfCancellationRequested();
                PublishModel(partial, destination, size, expected, token);
                return destination;
            }
            finally { File.Delete(partial); }
        }

        async Task<string> DirectMlPath(bool half, Action<string, float> progress, CancellationToken token)
        {
            string destination = Path.Combine(cache, Path.ChangeExtension(ModelFile(half), ".directml.onnx"));
            string expected = half ? DirectMlHalfHash : DirectMlFullHash;
            long size = half ? 380328705 : 757865920;
            if (HasModel(destination, size, expected, token)) return destination;
            string original = await ModelPath(half, progress, token).ConfigureAwait(false);
            string partial = destination + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                using (var source = File.OpenRead(original))
                using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write))
                    MotionBricksDirectMl.Rewrite(source, output, token);
                PublishModel(partial, destination, size, expected, token);
                return destination;
            }
            finally { File.Delete(partial); }
        }

        static void PublishModel(string partial, string destination, long size, string expected, CancellationToken token)
        {
            if (!HasModel(partial, size, expected, token))
                throw new InvalidDataException("MotionBricks model checksum does not match.");
            token.ThrowIfCancellationRequested();
            if (File.Exists(destination))
            {
                if (!HasModel(destination, size, expected, token)) File.Replace(partial, destination, null);
                return;
            }
            try { File.Move(partial, destination); }
            catch (IOException)
            {
                if (!HasModel(destination, size, expected, token)) throw;
            }
        }

        static bool HasModel(string path, long size, string expected, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var file = new FileInfo(path);
            if (!file.Exists || file.Length != size) return false;
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var input = file.OpenRead();
            if (input.Length != size) return false;
            var buffer = new byte[128 * 1024];
            int count;
            while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
            {
                token.ThrowIfCancellationRequested();
                sha.AppendData(buffer, 0, count);
            }
            token.ThrowIfCancellationRequested();
            return BitConverter.ToString(sha.GetHashAndReset()).Replace("-", "") == expected;
        }

        void Release()
        {
            engine?.Dispose();
            engine = null;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            gate.Wait();
            try { Release(); }
            finally { gate.Release(); }
        }
    }

    internal sealed class MotionBricksRange
    {
        internal const int ContextFrames = 4;
        internal const int ShortInterval = 4;
        internal const int MaxInterval = MotionBricks.MaxFrames - 1;

        internal sealed class Interval
        {
            internal int First, Last;
            internal bool EaseIn, EaseOut;
            internal SomaPose[] Context, Targets, Poses;
            internal float4[] Contacts;
        }

        internal readonly Interval[] Intervals;
        internal MotionBricksRange(Interval[] intervals) => Intervals = intervals;

        internal static int Pieces(int distance) => (distance + MaxInterval - 1) / MaxInterval;

        internal static float SampleTime(int index, int stepCount, bool easeIn, bool easeOut)
        {
            float t = (float)index / stepCount;
            const float width = .22f;
            float Ease(float u) => u * u * (2f - u);
            if (easeIn && t < width) return width * Ease(t / width);
            if (easeOut && t > 1f - width) return 1f - width * Ease((1f - t) / width);
            return t;
        }

        internal void Generate(MotionBricks engine, string provider, Action<string, float> progress, CancellationToken token)
        {
            var segment = new MotionSegment();
            for (int i = 0; i < Intervals.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var interval = Intervals[i];
                var context = interval.Context;
                if (!interval.EaseIn && i > 0 && Intervals[i - 1].Last == interval.First)
                {
                    var prior = Intervals[i - 1].Poses;
                    if (prior.Length >= ContextFrames)
                    {
                        context = new SomaPose[ContextFrames];
                        Array.Copy(prior, prior.Length - ContextFrames, context, 0, ContextFrames);
                    }
                }
                progress(provider, (float)i / Intervals.Length);
                int steps = interval.Last - interval.First;
                int tokens = math.clamp((int)math.round((steps + 7) / 4f), MotionBricks.MinTokens, MotionBricks.MaxTokens);
                engine.Generate(context, interval.Targets, true, tokens, tokens, segment);
                interval.Poses = new SomaPose[steps + 1];
                interval.Contacts = new float4[steps + 1];
                for (int f = 0; f <= steps; f++)
                {
                    float t = SampleTime(f, steps, interval.EaseIn, interval.EaseOut) * (segment.FrameCount - 1);
                    int a = (int)t, b = math.min(a + 1, segment.FrameCount - 1);
                    var pose = new SomaPose();
                    pose.Lerp(segment.Frames[a], segment.Frames[b], t - a);
                    interval.Poses[f] = pose;
                    interval.Contacts[f] = math.lerp(segment.Contacts[a], segment.Contacts[b], t - a);
                }
            }
            progress(provider, 1);
        }
    }
}
