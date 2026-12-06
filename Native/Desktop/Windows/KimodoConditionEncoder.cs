using System.IO;
using System.Text;
using Microsoft.ML.OnnxRuntime;

namespace KimodoCondition;

/// <summary>
/// Configuration options for <see cref="KimodoConditionEncoder"/>.
/// </summary>
public sealed class KimodoConditionOptions
{
    /// <summary>
    /// Number of CPU threads used by llama.dll (default: half of logical cores, clamped to 1..8).
    /// </summary>
    public int Threads { get; init; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    /// <summary>
    /// Number of layers to offload to GPU (0 = CPU only; -1 = all layers when a GPU ggml backend DLL is present).
    /// </summary>
    public int GpuLayers { get; init; } = 0;

    /// <summary>
    /// Maximum token length including BOS and EOS tokens (matches v4 training contract: 128).
    /// </summary>
    public int MaxTokens { get; init; } = 128;

    /// <summary>
    /// EmbeddingGemma 2 task prefix prepended before tokenization.
    /// </summary>
    public string PromptPrefix { get; init; } = KimodoConditionEncoder.DefaultPromptPrefix;

    /// <summary>
    /// Optional explicit directory containing <c>llama.dll</c>, <c>ggml.dll</c>, <c>ggml-base.dll</c>,
    /// <c>libomp.dll</c>, and <c>ggml-cpu-*.dll</c>. When null, probes <c>runtimes/win-x64/native</c>
    /// and <see cref="AppContext.BaseDirectory"/> automatically.
    /// </summary>
    public string? NativeLibraryDirectory { get; init; }

    /// <summary>
    /// Suppress llama.cpp info/debug stderr logs (default: true).
    /// </summary>
    public bool SuppressNativeLogs { get; init; } = true;

    /// <summary>
    /// Optional ONNX Runtime <see cref="SessionOptions"/> for <c>condition-head-v4.onnx</c>.
    /// </summary>
    public SessionOptions? OnnxSessionOptions { get; init; }
}

/// <summary>
/// In-process text-to-condition encoder for Kimodo / AvaAvaDance.
/// Loads <c>ardy-text-v4-Q8_0.gguf</c> directly via <c>llama.dll</c> (no external <c>llama-server</c> process)
/// and projects the 768D EmbeddingGemma 2 vector through <c>condition-head-v4.onnx</c> into a 2048D Kimodo
/// conditioning vector (<c>[root_1024, body_1024]</c>).
/// Thread-safe and reusable across any number of prompts.
/// </summary>
public sealed unsafe class KimodoConditionEncoder : IDisposable
{
    public const int EmbeddingDim = 768;
    public const int ConditionDim = 2048;
    public const string DefaultPromptPrefix = "task: sentence similarity | query: ";

    private static readonly string[] OnnxOutputNames = ["condition"];
    private static readonly long[] EmbeddingTensorShape = [1, EmbeddingDim];

    private readonly object _sync = new();
    private readonly int _maxTokens;
    private readonly string _promptPrefix;
    private readonly int _bosToken;
    private readonly int _eosToken;

    private nint _model;
    private nint _vocab;
    private nint _context;
    private nint _memory;
    private nint _batch;
    private InferenceSession? _headSession;
    private bool _disposed;

    public KimodoConditionEncoder(
        string ggufModelPath,
        string conditionHeadOnnxPath,
        KimodoConditionOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ggufModelPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(conditionHeadOnnxPath);

        if (!File.Exists(ggufModelPath))
            throw new FileNotFoundException($"GGUF model file not found: {ggufModelPath}", ggufModelPath);

        if (!File.Exists(conditionHeadOnnxPath))
            throw new FileNotFoundException($"ONNX condition head file not found: {conditionHeadOnnxPath}", conditionHeadOnnxPath);

        options ??= new KimodoConditionOptions();
        if (options.MaxTokens < 4)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxTokens must be at least 4.");

        _maxTokens = options.MaxTokens;
        _promptPrefix = options.PromptPrefix ?? string.Empty;

        try
        {
            _model = LoadModel(ggufModelPath, options, vocabularyOnly: false);

            var embdOut = LlamaNative.llama_model_n_embd_out(_model);
            if (embdOut != EmbeddingDim)
            {
                throw new InvalidDataException(
                    $"Unexpected GGUF output embedding dimension {embdOut}; expected {EmbeddingDim}.");
            }

            _vocab = LlamaNative.llama_model_get_vocab(_model);
            _bosToken = LlamaNative.llama_vocab_bos(_vocab);
            _eosToken = LlamaNative.llama_vocab_eos(_vocab);

            var threads = Math.Max(1, options.Threads);
            uint ctxSize = (uint)Math.Max(512, _maxTokens * 2);

            var ctxParams = LlamaNative.llama_context_default_params();
            ctxParams.NCtx = ctxSize;
            ctxParams.NBatch = ctxSize;
            ctxParams.NUbatch = ctxSize;
            ctxParams.NSeqMax = 1;
            ctxParams.NThreads = threads;
            ctxParams.NThreadsBatch = threads;
            ctxParams.PoolingType = (int)LlamaPoolingType.Mean;
            ctxParams.Embeddings = 1;
            ctxParams.NoPerf = 1;

            _context = LlamaNative.llama_init_from_model(_model, ctxParams);
            if (_context == 0)
            {
                var detail = LlamaNative.GetRecentErrorSummary();
                throw new InvalidOperationException(
                    "Failed to create llama_context for embedding extraction." +
                    (string.IsNullOrEmpty(detail) ? "" : $"{Environment.NewLine}{detail}"));
            }

            var actualPooling = LlamaNative.llama_pooling_type(_context);
            if (actualPooling != LlamaPoolingType.Mean)
            {
                throw new InvalidOperationException(
                    $"Expected MEAN pooling on llama_context, but got {actualPooling}.");
            }

            _memory = LlamaNative.llama_get_memory(_context);
            _batch = LlamaNative.llama_batch_ext_init(_context);
            if (_batch == 0)
                throw new InvalidOperationException("Failed to allocate llama_batch_ext.");

            _headSession = options.OnnxSessionOptions != null
                ? new InferenceSession(conditionHeadOnnxPath, options.OnnxSessionOptions)
                : new InferenceSession(conditionHeadOnnxPath);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Encodes a natural language motion prompt (Japanese, English, etc.) into a 2048D Kimodo conditioning vector.
    /// Null or whitespace input returns an all-zero 2048D vector matching Kimodo's unconditional CFG branch.
    /// </summary>
    public float[] Encode(string? text)
    {
        var result = new float[ConditionDim];
        Encode(text, result);
        return result;
    }

    /// <summary>
    /// Encodes a prompt into <paramref name="destination"/> (length must be at least 2048).
    /// </summary>
    public void Encode(string? text, Span<float> destination)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (destination.Length < ConditionDim)
            throw new ArgumentException($"Destination span must have length >= {ConditionDim}.", nameof(destination));

        if (string.IsNullOrWhiteSpace(text))
        {
            destination[..ConditionDim].Clear();
            return;
        }

        var embedding = EncodeEmbedding(text);
        ProjectEmbedding(embedding, destination);
    }

    /// <summary>
    /// Extracts the L2-normalized 768D EmbeddingGemma 2 vector for <paramref name="text"/>.
    /// </summary>
    public float[] EncodeEmbedding(string text)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(text);

        var embedding = new float[EmbeddingDim];

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var tokens = TokenizeAndTruncate(_promptPrefix + text);

            if (_memory != 0)
                LlamaNative.llama_memory_clear(_memory, 1);

            LlamaNative.llama_batch_ext_clear(_batch);

            for (int i = 0; i < tokens.Length; i++)
            {
                int idx = LlamaNative.llama_batch_ext_add_token(_batch, 0, tokens[i]);
                if (idx < 0)
                    throw new InvalidOperationException($"llama_batch_ext_add_token failed with code {idx}.");

                int pos = i;
                if (LlamaNative.llama_batch_ext_set_pos(_batch, idx, &pos) == 0)
                    throw new InvalidOperationException($"llama_batch_ext_set_pos failed at index {idx}.");

                if (LlamaNative.llama_batch_ext_set_output_embd(_batch, idx, 1) == 0)
                    throw new InvalidOperationException($"llama_batch_ext_set_output_embd failed at index {idx}.");
            }

            int rc = LlamaNative.llama_process(_context, LlamaProcessType.Decode, _batch);
            if (rc != 0)
            {
                var detail = LlamaNative.GetRecentErrorSummary();
                throw new InvalidOperationException(
                    $"llama_process failed with code {rc}." +
                    (string.IsNullOrEmpty(detail) ? "" : $"{Environment.NewLine}{detail}"));
            }

            float* raw = LlamaNative.llama_get_embeddings_seq(_context, 0);
            if (raw == null)
                throw new InvalidOperationException("llama_get_embeddings_seq returned null.");

            double sumSq = 0.0;
            for (int i = 0; i < EmbeddingDim; i++)
            {
                float v = raw[i];
                if (!float.IsFinite(v))
                    throw new InvalidDataException($"Non-finite embedding value at index {i}.");
                sumSq += (double)v * v;
            }

            double norm = Math.Sqrt(sumSq);
            double invNorm = norm > 0.0 ? 1.0 / norm : 0.0;
            for (int i = 0; i < EmbeddingDim; i++)
            {
                embedding[i] = (float)(raw[i] * invNorm);
            }
        }

        return embedding;
    }

    /// <summary>
    /// Projects a 768D EmbeddingGemma 2 vector through the ONNX condition head into a 2048D Kimodo condition vector.
    /// </summary>
    public float[] ProjectEmbedding(ReadOnlySpan<float> embedding768)
    {
        var result = new float[ConditionDim];
        ProjectEmbedding(embedding768, result);
        return result;
    }

    /// <summary>
    /// Projects a 768D EmbeddingGemma 2 vector into <paramref name="destination"/> (length must be at least 2048).
    /// </summary>
    public void ProjectEmbedding(ReadOnlySpan<float> embedding768, Span<float> destination)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (embedding768.Length != EmbeddingDim)
            throw new ArgumentException($"Expected {EmbeddingDim} embedding floats.", nameof(embedding768));
        if (destination.Length < ConditionDim)
            throw new ArgumentException($"Destination span must have length >= {ConditionDim}.", nameof(destination));

        var inputCopy = embedding768.ToArray();
        using var inputValue = OrtValue.CreateTensorValueFromMemory(inputCopy, EmbeddingTensorShape);
        using var runOptions = new RunOptions();
        var inputs = new Dictionary<string, OrtValue>(1) { ["embedding"] = inputValue };
        using var outputs = _headSession!.Run(runOptions, inputs, OnnxOutputNames);

        var outSpan = outputs[0].GetTensorDataAsSpan<float>();
        if (outSpan.Length != ConditionDim)
            throw new InvalidDataException($"Unexpected ONNX output size {outSpan.Length}; expected {ConditionDim}.");

        for (int i = 0; i < ConditionDim; i++)
        {
            float v = outSpan[i];
            if (!float.IsFinite(v))
                throw new InvalidDataException($"Non-finite condition value at index {i}.");
            destination[i] = v;
        }
    }

    internal static nint LoadModel(string path, KimodoConditionOptions options, bool vocabularyOnly)
    {
        LlamaNative.EnsureInitialized(options.NativeLibraryDirectory, options.SuppressNativeLogs);
        var modelParams = LlamaNative.llama_model_default_params();
        modelParams.NGpuLayers = options.GpuLayers;
        modelParams.VocabOnly = vocabularyOnly ? (byte)1 : (byte)0;
        var fullPath = Path.GetFullPath(path);
        var pathBytes = LlamaNative.EncodeUtf8NullTerminated(fullPath);
        fixed (byte* pathPointer = pathBytes)
        {
            var model = LlamaNative.llama_model_load_from_file(pathPointer, modelParams);
            if (model != 0)
                return model;
        }
        var detail = LlamaNative.GetRecentErrorSummary();
        throw new InvalidOperationException($"Failed to load GGUF model '{fullPath}'." +
            (string.IsNullOrEmpty(detail) ? "" : $"{Environment.NewLine}{detail}"));
    }

    internal static int[] Tokenize(nint vocab, string text, bool addSpecial)
    {
        var utf8 = Encoding.UTF8.GetBytes(text);
        int Count(int[] buffer)
        {
            fixed (byte* input = utf8)
            fixed (int* tokens = buffer)
                return LlamaNative.llama_tokenize(vocab, input, utf8.Length, tokens, buffer.Length,
                    addSpecial: addSpecial ? (byte)1 : (byte)0, parseSpecial: 0);
        }

        var buffer = new int[utf8.Length + 16];
        int count = Count(buffer);
        if (count < 0)
        {
            buffer = new int[checked(-count)];
            count = Count(buffer);
        }
        if (count < 0 || count > buffer.Length)
            throw new InvalidDataException($"Unexpected token count {count} for prompt.");
        Array.Resize(ref buffer, count);
        return buffer;
    }

    private int[] TokenizeAndTruncate(string text)
    {
        var buffer = Tokenize(_vocab, text, addSpecial: true);
        int count = buffer.Length;

        if (count < 2)
            throw new InvalidDataException($"Unexpected token count {count} for prompt.");

        if (buffer[0] != _bosToken || buffer[count - 1] != _eosToken)
        {
            throw new InvalidDataException(
                $"Unexpected Gemma BOS/EOS tokens: got [{buffer[0]}, ..., {buffer[count - 1]}], " +
                $"expected [{_bosToken}, ..., {_eosToken}].");
        }

        if (count > _maxTokens)
        {
            var truncated = new int[_maxTokens];
            Array.Copy(buffer, 0, truncated, 0, _maxTokens - 1);
            truncated[_maxTokens - 1] = buffer[count - 1];
            return truncated;
        }

        return buffer;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;

            _headSession?.Dispose();
            _headSession = null;

            if (_batch != 0)
            {
                LlamaNative.llama_batch_ext_free(_batch);
                _batch = 0;
            }

            if (_context != 0)
            {
                LlamaNative.llama_free(_context);
                _context = 0;
                _memory = 0;
            }

            if (_model != 0)
            {
                LlamaNative.llama_model_free(_model);
                _model = 0;
                _vocab = 0;
            }
        }
    }
}
