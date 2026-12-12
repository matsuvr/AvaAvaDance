using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AvaAvaDance.Desktop;

internal sealed class MotionSuggestionHost : IDisposable
{
    private sealed record Result(MotionSuggestionPromptUsage Usage, float[]? Motion);

    private sealed class Job
    {
        internal readonly long Request;
        internal readonly CancellationTokenSource Cancellation = new();
        internal readonly Task<Result> Result;
        internal readonly bool MeasureOnly;
        internal int Progress;

        internal Job(MotionSuggestionHost host, long request, string prompt, int frames, bool japaneseContext, bool useGpu)
        {
            Request = request;
            MeasureOnly = frames == 0;
            Result = Task.Run(() => host.Propose(prompt, frames, japaneseContext, useGpu, this));
        }
    }

    private readonly object gate = new();
    private readonly string models = Path.Combine(AppContext.BaseDirectory, "models", "motion_suggestion");
    private MotionSuggestionConditionService? condition;
    private KimodoMotionSuggestion? denoiser;
    private Job? current;
    private bool disposed;

    internal int Invoke(int operation, nint data, int size, int frames, long request, out int progress,
        bool japaneseContext = false)
    {
        lock (gate)
        {
            progress = 0;
            if (disposed || request == 0)
                return MotionSuggestionProtocol.Unavailable;

            switch (operation)
            {
                case MotionSuggestionProtocol.Start:
                case MotionSuggestionProtocol.StartCpu:
                case MotionSuggestionProtocol.CheckPrompt:
                    if (current is { Result.IsCompleted: false })
                        return MotionSuggestionProtocol.Pending;
                    if (size is <= 0 or > MotionSuggestionProtocol.MaxPromptBytes || data == 0 ||
                        (operation != MotionSuggestionProtocol.CheckPrompt &&
                         (frames is < MotionSuggestionProtocol.MinFrames or > MotionSuggestionProtocol.MaxFrames)))
                        return MotionSuggestionProtocol.Unavailable;
                    var prompt = Marshal.PtrToStringUTF8(data, size);
                    if (string.IsNullOrWhiteSpace(prompt))
                        return MotionSuggestionProtocol.Unavailable;
                    if (current != null)
                    {
                        _ = current.Result.Exception;
                        current.Cancellation.Dispose();
                    }
                    current = new Job(this, request, prompt, operation == MotionSuggestionProtocol.CheckPrompt ? 0 : frames,
                        japaneseContext, operation == MotionSuggestionProtocol.Start);
                    return MotionSuggestionProtocol.Ready;

                case MotionSuggestionProtocol.Poll:
                    return Poll(data, size, request, out progress);

                case MotionSuggestionProtocol.Cancel:
                    if (current?.Request != request)
                        return MotionSuggestionProtocol.Unavailable;
                    current.Cancellation.Cancel();
                    return MotionSuggestionProtocol.Ready;

                default:
                    return MotionSuggestionProtocol.Unavailable;
            }
        }
    }

    private int Poll(nint data, int size, long request, out int progress)
    {
        progress = 0;
        if (current?.Request != request)
            return MotionSuggestionProtocol.Unavailable;
        progress = Volatile.Read(ref current.Progress);
        var task = current.Result;
        if (!task.IsCompleted)
            return MotionSuggestionProtocol.Pending;
        if (data == 0 || size <= 0)
            return MotionSuggestionProtocol.Unavailable;

        bool measureOnly = current.MeasureOnly;
        current.Cancellation.Dispose();
        current = null;
        try
        {
            var result = task.GetAwaiter().GetResult();
            if (result.Motion is { } output)
            {
                if (size / sizeof(float) != output.Length)
                    return MotionSuggestionProtocol.Unavailable;
                Marshal.Copy(output, 0, data, output.Length);
                return MotionSuggestionProtocol.Ready;
            }
            if (size < MotionSuggestionPromptUsage.Size)
                return MotionSuggestionProtocol.Unavailable;
            var usage = result.Usage;
            int[] values = [usage.Japanese ? 1 : 0, usage.Characters, usage.Tokens, usage.TotalTokens];
            Marshal.Copy(values, 0, data, values.Length);
            return measureOnly ? MotionSuggestionProtocol.Ready : MotionSuggestionProtocol.PromptTooLong;
        }
        catch (Exception error)
        {
            var bytes = Encoding.UTF8.GetBytes(error.Message);
            if (bytes.Length == 0 || bytes.Length > size)
                return MotionSuggestionProtocol.Unavailable;
            Marshal.Copy(bytes, 0, data, bytes.Length);
            return -bytes.Length;
        }
    }

    private Result Propose(string prompt, int frames, bool japaneseContext, bool useGpu, Job job)
    {
        var token = job.Cancellation.Token;
        token.ThrowIfCancellationRequested();
        condition ??= new MotionSuggestionConditionService(models);
        var usage = condition.MeasurePrompt(prompt, japaneseContext);
        token.ThrowIfCancellationRequested();
        if (job.MeasureOnly || !usage.Fits)
            return new Result(usage, null);
        var features = condition.EncodePrompt(prompt);
        token.ThrowIfCancellationRequested();
        if (denoiser?.GpuRequested != useGpu)
        {
            denoiser?.Dispose();
            denoiser = null;
            denoiser = new KimodoMotionSuggestion(Path.Combine(models, "kimodo-denoiser.onnx"), useGpu);
        }
        return new Result(usage, denoiser.Propose(features, frames, Random.Shared.Next(),
            step => Volatile.Write(ref job.Progress, step), token));
    }

    public void Dispose()
    {
        Job? job;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            job = current;
            current = null;
            job?.Cancellation.Cancel();
        }
        if (job != null)
        {
            try { job.Result.GetAwaiter().GetResult(); }
            catch (Exception) { }
            job.Cancellation.Dispose();
        }
        try { denoiser?.Dispose(); }
        finally { condition?.Dispose(); }
    }
}
