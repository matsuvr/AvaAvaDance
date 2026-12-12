using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using KimodoCondition;
using Microsoft.ML.OnnxRuntime;

namespace AvaAvaDance.Desktop;

internal sealed class MotionSuggestionConditionService : IDisposable
{
    private readonly string modelsDirectory;
    private readonly KimodoConditionOptions options = new() { MaxTokens = MotionSuggestionProtocol.ModelTokens };
    private nint vocabularyModel;
    private KimodoConditionEncoder? encoder;

    static MotionSuggestionConditionService()
    {
        NativeLibrary.SetDllImportResolver(typeof(InferenceSession).Assembly, (name, _, _) =>
            name == "onnxruntime" ? NativeLibrary.Load(Path.Combine(
                AppContext.BaseDirectory, "AvaAvaDance_Data", "Plugins", "x86_64", "onnxruntime.dll"),
                typeof(InferenceSession).Assembly, DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.SafeDirectories) : 0);
    }

    internal MotionSuggestionConditionService(string modelsDirectory) => this.modelsDirectory = modelsDirectory;

    private string GgufPath => Path.Combine(modelsDirectory, "ardy-text-v4-Q8_0.gguf");

    internal MotionSuggestionPromptUsage MeasurePrompt(string text, bool japaneseContext)
    {
        if (vocabularyModel == 0)
            vocabularyModel = KimodoConditionEncoder.LoadModel(GgufPath, options, vocabularyOnly: true);
        var vocabulary = LlamaNative.llama_model_get_vocab(vocabularyModel);
        var tokens = KimodoConditionEncoder.Tokenize(vocabulary, text, addSpecial: false);
        var modelTokens = KimodoConditionEncoder.Tokenize(vocabulary, options.PromptPrefix + text, addSpecial: true);
        return new MotionSuggestionPromptUsage(UsesJapaneseLimit(text, japaneseContext),
            new StringInfo(text).LengthInTextElements, tokens.Length, modelTokens.Length);
    }

    private static bool UsesJapaneseLimit(string text, bool japaneseContext)
    {
        bool hasHan = false, hasOtherLetters = false;
        foreach (Rune rune in text.EnumerateRunes())
        {
            int scalar = rune.Value;
            if (scalar is >= 0x3041 and <= 0x309F or >= 0x30A1 and <= 0x30FA or 0x30FC
                or >= 0x31F0 and <= 0x31FF or >= 0xFF66 and <= 0xFF9F or >= 0x1B000 and <= 0x1B16F)
                return true;
            if (scalar is >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF
                or >= 0x20000 and <= 0x323AF or 0x3005 or 0x3007)
                hasHan = true;
            else if (Rune.IsLetter(rune))
                hasOtherLetters = true;
        }
        return japaneseContext && hasHan && !hasOtherLetters;
    }

    internal float[] EncodePrompt(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new float[KimodoConditionEncoder.ConditionDim];

        encoder ??= new KimodoConditionEncoder(
            GgufPath, Path.Combine(modelsDirectory, "condition-head-v4.onnx"), options);
        return encoder.Encode(text);
    }

    public void Dispose()
    {
        encoder?.Dispose();
        encoder = null;
        if (vocabularyModel != 0)
        {
            LlamaNative.llama_model_free(vocabularyModel);
            vocabularyModel = 0;
        }
    }
}
