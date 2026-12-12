using System.IO;
using KimodoCondition;
using Microsoft.ML.OnnxRuntime;

namespace AvaAvaDance.Desktop;

internal sealed class KimodoMotionSuggestion : IDisposable
{
    private const int MotionFeatures = 366;
    private const int TrainingSteps = 1000;
    private static readonly string[] DenoiseOutput = ["clean"];
    private static readonly string[] FinalOutputs = ["pose", "reference"];
    private static readonly Step[] Schedule = BuildSchedule();
    private readonly string modelPath;
    private InferenceSession session;
    internal bool GpuRequested { get; }
    internal bool UsingGpu { get; private set; }

    private readonly record struct Step(int Timestep, float ReciprocalAlpha, float NoiseDivisor,
        float SignalWeight, float NoiseWeight);

    internal KimodoMotionSuggestion(string modelPath, bool useGpu)
    {
        this.modelPath = modelPath;
        GpuRequested = useGpu;
        if (useGpu)
        {
            try
            {
                using var options = new SessionOptions();
                InferenceGpu.ConfigureDirectMl(options);
                session = new InferenceSession(modelPath, options);
                UsingGpu = true;
                return;
            }
            catch (Exception ex) when (ex is OnnxRuntimeException or EntryPointNotFoundException or DllNotFoundException or NotSupportedException)
            {
            }
        }
        session = OpenCpu();
    }

    private InferenceSession OpenCpu()
    {
        using var options = new SessionOptions { IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8) };
        return new InferenceSession(modelPath, options);
    }

    internal float[] Propose(float[] condition, int frames, int seed, Action<int> progress, CancellationToken cancellation)
    {
        if (condition.Length != KimodoConditionEncoder.ConditionDim)
            throw new ArgumentException("Expected the projected 2048-value Kimodo condition.", nameof(condition));
        if (frames is < MotionSuggestionProtocol.MinFrames or > MotionSuggestionProtocol.MaxFrames)
            throw new ArgumentOutOfRangeException(nameof(frames));

        try
        {
            return Generate(condition, frames, seed, progress, cancellation);
        }
        catch (Exception ex) when (UsingGpu && ex is (OnnxRuntimeException or InvalidDataException))
        {
            cancellation.ThrowIfCancellationRequested();
            var cpu = OpenCpu();
            session.Dispose();
            session = cpu;
            UsingGpu = false;
            progress(0);
            return Generate(condition, frames, seed, progress, cancellation);
        }
    }

    private float[] Generate(float[] condition, int frames, int seed, Action<int> progress, CancellationToken cancellation)
    {
        int inferenceFrames = Math.Max(MotionSuggestionProtocol.Fps, frames);
        var motion = new float[inferenceFrames * MotionFeatures];
        var random = new Random(seed);
        for (int i = 0; i < motion.Length; i += 2)
        {
            double radius = Math.Sqrt(-2 * Math.Log(1 - random.NextDouble()));
            double angle = 2 * Math.PI * random.NextDouble();
            motion[i] = (float)(radius * Math.Cos(angle));
            motion[i + 1] = (float)(radius * Math.Sin(angle));
        }

        var timestep = new long[1];
        using var inputMotion = OrtValue.CreateTensorValueFromMemory(motion, [1, inferenceFrames, MotionFeatures]);
        using var inputText = OrtValue.CreateTensorValueFromMemory(condition, [1, 1, KimodoConditionEncoder.ConditionDim]);
        using var inputTime = OrtValue.CreateTensorValueFromMemory(timestep, [1]);
        using var run = new RunOptions();
        var inputs = new Dictionary<string, OrtValue>
        {
            ["motion"] = inputMotion, ["condition"] = inputText, ["timestep"] = inputTime
        };
        for (int index = Schedule.Length - 1; index > 0; index--)
        {
            cancellation.ThrowIfCancellationRequested();
            var step = Schedule[index];
            timestep[0] = step.Timestep;
            using var result = session.Run(run, inputs, DenoiseOutput);
            var clean = result[0].GetTensorDataAsSpan<float>();
            if (clean.Length != motion.Length)
                throw new InvalidDataException("Unexpected Kimodo denoiser output length.");
            for (int i = 0; i < motion.Length; i++)
            {
                float noise = (step.ReciprocalAlpha * motion[i] - clean[i]) / step.NoiseDivisor;
                motion[i] = step.SignalWeight * clean[i] + step.NoiseWeight * noise;
            }
            progress(Schedule.Length - index);
        }

        cancellation.ThrowIfCancellationRequested();
        timestep[0] = Schedule[0].Timestep;
        using var final = session.Run(run, inputs, FinalOutputs);
        var pose = final[0].GetTensorDataAsSpan<float>();
        var reference = final[1].GetTensorDataAsSpan<float>();
        if (pose.Length != inferenceFrames * MotionSuggestionProtocol.FrameValues ||
            reference.Length != MotionSuggestionProtocol.RestValues)
            throw new InvalidDataException("Unexpected Kimodo SOMA30 pose or reference shape.");
        var output = new float[MotionSuggestionProtocol.ResultValues(frames)];
        reference.CopyTo(output);
        pose[..(frames * MotionSuggestionProtocol.FrameValues)].CopyTo(output.AsSpan(reference.Length));
        if (!Array.TrueForAll(output, float.IsFinite))
            throw new InvalidDataException("Kimodo returned non-finite poses.");
        cancellation.ThrowIfCancellationRequested();
        progress(Schedule.Length);
        return output;
    }

    private static Step[] BuildSchedule()
    {
        static double AlphaBar(double t) => Math.Pow(Math.Cos((t + 0.008) / 1.008 * Math.PI / 2), 2);
        var cumulative = new float[TrainingSteps];
        double product = 1;
        for (int i = 0; i < cumulative.Length; i++)
        {
            float beta = (float)Math.Min(1 - AlphaBar((i + 1d) / TrainingSteps) / AlphaBar((double)i / TrainingSteps), 0.999);
            product *= 1f - beta;
            cumulative[i] = (float)product;
        }

        var schedule = new Step[MotionSuggestionProtocol.Steps];
        float previousTrainingAlpha = 1, previousAlpha = 1;
        product = 1;
        float stride = (TrainingSteps - 1f) / (schedule.Length - 1);
        for (int i = 0; i < schedule.Length; i++)
        {
            int at = (int)MathF.Round(i * stride);
            float alpha = cumulative[at];
            float beta = 1f - alpha / previousTrainingAlpha;
            product *= 1f - beta;
            float sampledAlpha = MathF.Max((float)product, 1e-9f);
            schedule[i] = new Step(at, 1f / MathF.Sqrt(sampledAlpha),
                MathF.Sqrt((1f - sampledAlpha) / sampledAlpha),
                MathF.Sqrt(previousAlpha), MathF.Sqrt(1f - previousAlpha));
            previousTrainingAlpha = alpha;
            previousAlpha = sampledAlpha;
        }
        return schedule;
    }

    public void Dispose() => session.Dispose();
}
