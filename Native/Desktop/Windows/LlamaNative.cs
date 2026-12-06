using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace KimodoCondition;

internal enum LlamaPoolingType
{
    Unspecified = -1,
    None = 0,
    Mean = 1,
    Cls = 2,
    Last = 3,
    Rank = 4,
}

internal enum LlamaAttentionType
{
    Unspecified = -1,
    Causal = 0,
    NonCausal = 1,
}

internal enum LlamaProcessType
{
    Encode = 0,
    Decode = 1,
}

internal enum GgmlLogLevel
{
    None = 0,
    Debug = 1,
    Info = 2,
    Warn = 3,
    Error = 4,
    Cont = 5,
}

/// <summary>
/// Exact ABI layout of <c>struct llama_model_params</c> from llama.cpp b13006 (<c>sizeof == 80</c> on x64).
/// Always obtain initial defaults from <see cref="LlamaNative.llama_model_default_params"/>.
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 80)]
internal struct LlamaModelParams
{
    [FieldOffset(0)] public nint Devices;
    [FieldOffset(8)] public nint TensorBuftOverrides;
    [FieldOffset(16)] public int NGpuLayers;
    [FieldOffset(20)] public int SplitMode;
    [FieldOffset(24)] public int LoadMode;
    [FieldOffset(28)] public int LazyMode;
    [FieldOffset(32)] public int MainGpu;
    [FieldOffset(40)] public nint TensorSplit;
    [FieldOffset(48)] public nint ProgressCallback;
    [FieldOffset(56)] public nint ProgressCallbackUserData;
    [FieldOffset(64)] public nint KvOverrides;
    [FieldOffset(72)] public byte VocabOnly;
    [FieldOffset(73)] public byte CheckTensors;
    [FieldOffset(74)] public byte UseExtraBufts;
    [FieldOffset(75)] public byte NoHost;
    [FieldOffset(76)] public byte NoAlloc;
    [FieldOffset(77)] public byte LoadMtp;
}

/// <summary>
/// Exact ABI layout of <c>struct llama_context_params</c> from llama.cpp b13006 (<c>sizeof == 176</c> on x64).
/// Always obtain initial defaults from <see cref="LlamaNative.llama_context_default_params"/>.
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 176)]
internal struct LlamaContextParams
{
    [FieldOffset(0)] public uint NCtx;
    [FieldOffset(4)] public uint NBatch;
    [FieldOffset(8)] public uint NUbatch;
    [FieldOffset(12)] public uint NSeqMax;
    [FieldOffset(16)] public uint NRsSeq;
    [FieldOffset(20)] public uint NOutputsMax;
    [FieldOffset(24)] public uint NOutputsMaxPerSeq;
    [FieldOffset(28)] public int NThreads;
    [FieldOffset(32)] public int NThreadsBatch;
    [FieldOffset(36)] public int CtxType;
    [FieldOffset(40)] public int RopeScalingType;
    [FieldOffset(44)] public int PoolingType;
    [FieldOffset(48)] public int AttentionType;
    [FieldOffset(52)] public int FlashAttnType;
    [FieldOffset(56)] public float RopeFreqBase;
    [FieldOffset(60)] public float RopeFreqScale;
    [FieldOffset(64)] public float YarnExtFactor;
    [FieldOffset(68)] public float YarnAttnFactor;
    [FieldOffset(72)] public float YarnBetaFast;
    [FieldOffset(76)] public float YarnBetaSlow;
    [FieldOffset(80)] public uint YarnOrigCtx;
    [FieldOffset(88)] public nint CbEval;
    [FieldOffset(96)] public nint CbEvalUserData;
    [FieldOffset(104)] public int TypeK;
    [FieldOffset(108)] public int TypeV;
    [FieldOffset(112)] public nuint MoeCacheSize;
    [FieldOffset(120)] public float MoeCacheCpuShare;
    [FieldOffset(128)] public nint AbortCallback;
    [FieldOffset(136)] public nint AbortCallbackData;
    [FieldOffset(144)] public byte Embeddings;
    [FieldOffset(145)] public byte OffloadKqv;
    [FieldOffset(146)] public byte NoPerf;
    [FieldOffset(147)] public byte OpOffload;
    [FieldOffset(148)] public byte SwaFull;
    [FieldOffset(149)] public byte KvUnified;
    [FieldOffset(152)] public nint Samplers;
    [FieldOffset(160)] public nuint NSamplers;
    [FieldOffset(168)] public nint CtxOther;
}

internal static unsafe class LlamaNative
{
    private const string LlamaLib = "llama";
    private const string GgmlLib = "ggml";
    private const string GgmlBaseLib = "ggml-base";

    private static readonly object InitLock = new();
    private static bool s_initialized;
    private static string? s_resolvedNativeDir;
    private static nint s_llamaHandle;
    private static nint s_ggmlHandle;
    private static nint s_ggmlBaseHandle;

    private static readonly object LogLock = new();
    private static readonly Queue<string> s_recentErrors = new();

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SilentLogCallback(int level, byte* text, nint userData)
    {
        if (level == (int)GgmlLogLevel.Error && text != null)
        {
            var msg = Marshal.PtrToStringUTF8((nint)text);
            if (!string.IsNullOrWhiteSpace(msg))
            {
                lock (LogLock)
                {
                    s_recentErrors.Enqueue(msg.TrimEnd());
                    while (s_recentErrors.Count > 16)
                        s_recentErrors.Dequeue();
                }
            }
        }
    }

    internal static string GetRecentErrorSummary()
    {
        lock (LogLock)
        {
            return s_recentErrors.Count == 0
                ? string.Empty
                : string.Join(Environment.NewLine, s_recentErrors);
        }
    }

    internal static void EnsureInitialized(string? nativeLibraryDirectory, bool suppressLogs)
    {
        lock (InitLock)
        {
            if (s_initialized)
                return;

            var dir = ResolveNativeDirectory(nativeLibraryDirectory);
            s_resolvedNativeDir = dir;

            if (dir != null)
            {
                PreloadDependencies(dir);
            }

            NativeLibrary.SetDllImportResolver(typeof(LlamaNative).Assembly, ResolveLibrary);

            if (suppressLogs)
            {
                delegate* unmanaged[Cdecl]<int, byte*, nint, void> cb = &SilentLogCallback;
                llama_log_set(cb, 0);
                ggml_log_set(cb, 0);
            }

            if (ggml_backend_reg_count() == 0)
            {
                if (dir != null)
                {
                    var dirBytes = EncodeUtf8NullTerminated(dir);
                    fixed (byte* pDir = dirBytes)
                    {
                        ggml_backend_load_all_from_path(pDir);
                    }
                }

                if (ggml_backend_reg_count() == 0)
                {
                    ggml_backend_load_all();
                }
            }

            llama_backend_init();

            if (ggml_backend_reg_count() == 0)
            {
                throw new DllNotFoundException(
                    $"Failed to load any ggml compute backend plugins (ggml-cpu-*.dll). " +
                    $"Checked directory: '{dir ?? AppContext.BaseDirectory}'.");
            }

            s_initialized = true;
        }
    }

    private static string? ResolveNativeDirectory(string? explicitDir)
    {
        var probeFile = OperatingSystem.IsWindows() ? "llama.dll" : "libllama.so";

        if (!string.IsNullOrWhiteSpace(explicitDir))
        {
            var full = Path.GetFullPath(explicitDir);
            if (!File.Exists(Path.Combine(full, probeFile)))
            {
                throw new FileNotFoundException(
                    $"Specified NativeLibraryDirectory does not contain {probeFile}: {full}",
                    Path.Combine(full, probeFile));
            }
            return full;
        }

        var rid = OperatingSystem.IsWindows() ? "win-x64" : "linux-x64";
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "runtimes", rid, "native"),
            AppContext.BaseDirectory,
        ];

        foreach (var candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, probeFile)))
                return candidate;
        }

        return null;
    }

    private static void PreloadDependencies(string dir)
    {
        if (OperatingSystem.IsWindows())
        {
            string[] ordered = ["libomp.dll", "ggml-base.dll", "ggml.dll", "llama.dll"];
            foreach (var file in ordered)
            {
                var path = Path.Combine(dir, file);
                if (!File.Exists(path))
                    continue;

                var handle = NativeLibrary.Load(path);
                if (file.Equals("ggml-base.dll", StringComparison.OrdinalIgnoreCase))
                    s_ggmlBaseHandle = handle;
                else if (file.Equals("ggml.dll", StringComparison.OrdinalIgnoreCase))
                    s_ggmlHandle = handle;
                else if (file.Equals("llama.dll", StringComparison.OrdinalIgnoreCase))
                    s_llamaHandle = handle;
            }
        }
        else
        {
            string[] ordered = ["libggml-base.so", "libggml.so", "libllama.so"];
            foreach (var file in ordered)
            {
                var path = Path.Combine(dir, file);
                if (!File.Exists(path))
                    continue;

                var handle = NativeLibrary.Load(path);
                if (file == "libggml-base.so")
                    s_ggmlBaseHandle = handle;
                else if (file == "libggml.so")
                    s_ggmlHandle = handle;
                else if (file == "libllama.so")
                    s_llamaHandle = handle;
            }
        }
    }

    private static nint ResolveLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName == LlamaLib && s_llamaHandle != 0)
            return s_llamaHandle;

        if (libraryName == GgmlLib && s_ggmlHandle != 0)
            return s_ggmlHandle;

        if (libraryName == GgmlBaseLib && s_ggmlBaseHandle != 0)
            return s_ggmlBaseHandle;

        if (s_resolvedNativeDir != null)
        {
            var fileName = libraryName switch
            {
                LlamaLib => OperatingSystem.IsWindows() ? "llama.dll" : "libllama.so",
                GgmlLib => OperatingSystem.IsWindows() ? "ggml.dll" : "libggml.so",
                GgmlBaseLib => OperatingSystem.IsWindows() ? "ggml-base.dll" : "libggml-base.so",
                _ => null,
            };

            if (fileName != null)
            {
                var fullPath = Path.Combine(s_resolvedNativeDir, fileName);
                if (File.Exists(fullPath) && NativeLibrary.TryLoad(fullPath, out var handle))
                    return handle;
            }
        }

        return NativeLibrary.TryLoad(libraryName, assembly, searchPath, out var defaultHandle)
            ? defaultHandle
            : 0;
    }

    internal static byte[] EncodeUtf8NullTerminated(string value)
    {
        var byteCount = Encoding.UTF8.GetByteCount(value);
        var buffer = new byte[byteCount + 1];
        Encoding.UTF8.GetBytes(value, buffer);
        buffer[byteCount] = 0;
        return buffer;
    }


    [DllImport(GgmlLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern nuint ggml_backend_reg_count();

    [DllImport(GgmlLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void ggml_backend_load_all();

    [DllImport(GgmlLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void ggml_backend_load_all_from_path(byte* dirPathUtf8);


    [DllImport(GgmlBaseLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void ggml_log_set(
        delegate* unmanaged[Cdecl]<int, byte*, nint, void> logCallback,
        nint userData);


    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void llama_backend_init();

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void llama_log_set(
        delegate* unmanaged[Cdecl]<int, byte*, nint, void> logCallback,
        nint userData);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern LlamaModelParams llama_model_default_params();

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern LlamaContextParams llama_context_default_params();

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern nint llama_model_load_from_file(byte* pathModelUtf8, LlamaModelParams @params);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void llama_model_free(nint model);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern nint llama_model_get_vocab(nint model);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int llama_model_n_embd_out(nint model);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int llama_vocab_bos(nint vocab);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int llama_vocab_eos(nint vocab);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int llama_tokenize(
        nint vocab,
        byte* textUtf8,
        int textLen,
        int* tokens,
        int nTokensMax,
        byte addSpecial,
        byte parseSpecial);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern nint llama_init_from_model(nint model, LlamaContextParams @params);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void llama_free(nint ctx);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern nint llama_get_memory(nint ctx);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void llama_memory_clear(nint mem, byte data);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern LlamaPoolingType llama_pooling_type(nint ctx);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern nint llama_batch_ext_init(nint ctx);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void llama_batch_ext_free(nint batch);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void llama_batch_ext_clear(nint batch);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int llama_batch_ext_add_token(nint batch, int seqId, int tokenId);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern byte llama_batch_ext_set_pos(nint batch, int idx, int* pos);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern byte llama_batch_ext_set_output_embd(nint batch, int idx, byte value);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int llama_process(nint ctx, LlamaProcessType type, nint batch);

    [DllImport(LlamaLib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern float* llama_get_embeddings_seq(nint ctx, int seqId);
}
