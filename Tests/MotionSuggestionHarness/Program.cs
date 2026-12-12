using AvaAvaDance;
using AvaAvaDance.Desktop;
using System.Runtime.InteropServices;
using System.Text;

if (args.Length != 1)
    throw new ArgumentException("Pass the directory of the published Windows application.");

string app = Path.GetFullPath(args[0]);
AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", app);
string models = Path.Combine(app, "models", "motion_suggestion");
using var encoder = new MotionSuggestionConditionService(models);
var japanese = encoder.MeasurePrompt(new string('あ', 100), japaneseContext: false);
Require(japanese.Japanese && japanese.Characters == 100 && japanese.Fits, "Japanese 100-character limit accepts kana");
Require(!encoder.MeasurePrompt(new string('あ', 101), japaneseContext: false).Fits, "Japanese 101 characters rejected");
Require(encoder.MeasurePrompt("は\u3099👩‍👩‍👧‍👧", japaneseContext: false).Characters == 2,
    "Combining marks and emoji are counted as visible characters");
Require(encoder.MeasurePrompt("起立", japaneseContext: true).Japanese &&
    !encoder.MeasurePrompt("起立", japaneseContext: false).Japanese, "Han-only text follows display language");
Require(!encoder.MeasurePrompt("慢慢向前走，然后轻轻鞠躬", japaneseContext: false).Japanese &&
    !encoder.MeasurePrompt("천천히 앞으로 걸어간다", japaneseContext: true).Japanese, "Chinese and Korean use token limits");
string English(int count) => string.Join(" ", Enumerable.Repeat("walk", count));
var english = encoder.MeasurePrompt(English(100), japaneseContext: true);
Require(!english.Japanese && english.Tokens == 100 && english.TotalTokens > english.Tokens && english.Fits,
    "English 100 content tokens fit including preprocessing");
var tooMany = encoder.MeasurePrompt(English(101), japaneseContext: true);
Require(tooMany.Tokens == 101 && !tooMany.Fits, "English 101 content tokens rejected");
string longEnglish = string.Join(" ", Enumerable.Repeat("forward", 100));
Require(longEnglish.Length > 512 && encoder.MeasurePrompt(longEnglish, japaneseContext: true).Fits,
    "An input within the token limit can exceed the previous character cap");
string rareJapanese = "あ" + string.Concat(Enumerable.Range(0x1FAE0, 90).Select(char.ConvertFromUtf32));
var modelLimit = encoder.MeasurePrompt(rareJapanese, japaneseContext: true);
Require(modelLimit.Japanese && modelLimit.Characters <= 100 && modelLimit.TotalTokens > 128 && !modelLimit.Fits,
    "The prompt can reach the model limit before its Japanese character limit");
Require(new MotionSuggestionPromptUsage(true, 100, 116, 128).Fits, "Exactly 128 prepared tokens are permitted");
Console.WriteLine("PASS Japanese character, multilingual token and model input limits");

var first = encoder.EncodePrompt("うれしくてつい足取りが弾む");
var second = encoder.EncodePrompt("うれしくてつい足取りが弾む");
Require(first.Length == 2048 && first.All(float.IsFinite) && first.Any(v => v != 0), "Finite Japanese condition");
Require(first.Select(BitConverter.SingleToInt32Bits).SequenceEqual(second.Select(BitConverter.SingleToInt32Bits)),
    "Bit-identical Japanese condition");
foreach (string? prompt in new[] { "", "\t　\r\n", null })
{
    var empty = encoder.EncodePrompt(prompt);
    Require(empty.Length == 2048 && empty.All(v => BitConverter.SingleToInt32Bits(v) == 0), "Unconditional vector");
}
foreach (string prompt in new[] { "A small bow", "轻轻地鞠躬" })
{
    var other = encoder.EncodePrompt(prompt);
    Require(other.Length == 2048 && other.All(float.IsFinite) && !first.SequenceEqual(other),
        "Different multilingual condition");
}
Console.WriteLine("PASS motion suggestion text conditioning");

var modelPath = Path.Combine(models, "kimodo-denoiser.onnx");
using var denoiser = new KimodoMotionSuggestion(modelPath, useGpu: true);
const int frames = 31;
int completed = 0;
var motion = denoiser.Propose(first, frames, 42, step => completed = step, CancellationToken.None);
Require(completed == 100 && motion.Length == MotionSuggestionProtocol.ResultValues(frames) && motion.All(float.IsFinite),
    "100 denoising steps and finite SOMA30 motion");
int rest = MotionSuggestionProtocol.RestValues, stride = MotionSuggestionProtocol.FrameValues;
Require(!motion.AsSpan(rest, stride).SequenceEqual(motion.AsSpan(rest + (frames - 1) * stride, stride)), "Pose changes across frames");
if (Microsoft.ML.OnnxRuntime.OrtEnv.Instance().GetEpDevices().Any(d => d.EpName == "DmlExecutionProvider"))
    Require(denoiser.UsingGpu, "DirectML ran the full denoising schedule");
using var cpu = new KimodoMotionSuggestion(modelPath, useGpu: false);
Require(!cpu.UsingGpu, "Disabling acceleration selects CPU");
var single = cpu.Propose(first, 1, 17, _ => { }, CancellationToken.None);
Require(single.Length == MotionSuggestionProtocol.ResultValues(1) && single.All(float.IsFinite),
    "A one-frame gap receives exactly one finite pose");
Console.WriteLine("PASS Kimodo SOMA30 inference");

using var host = new MotionSuggestionHost();
const string bow = "A small bow";
var text = Marshal.StringToCoTaskMemUTF8(bow);
try
{
    Require(host.Invoke(MotionSuggestionProtocol.Start, text, Encoding.UTF8.GetByteCount(bow), frames, 2, out _) == MotionSuggestionProtocol.Ready,
        "Motion request accepted");
    Require(host.Invoke(MotionSuggestionProtocol.Poll, 0, 0, frames, 1, out _) == MotionSuggestionProtocol.Unavailable,
        "Old request cannot take the new result");
    Require(host.Invoke(MotionSuggestionProtocol.Cancel, 0, 0, frames, 1, out _) == MotionSuggestionProtocol.Unavailable,
        "Old request cannot cancel the new request");
    Require(host.Invoke(MotionSuggestionProtocol.Cancel, 0, 0, frames, 2, out _) == MotionSuggestionProtocol.Ready,
        "Current request can cancel");
}
finally { Marshal.FreeCoTaskMem(text); }
using (var rejectedHost = new MotionSuggestionHost())
{
    var overlong = English(101);
    var bytes = Encoding.UTF8.GetBytes(overlong);
    var input = Marshal.AllocHGlobal(bytes.Length);
    var output = Marshal.AllocHGlobal(MotionSuggestionPromptUsage.Size);
    try
    {
        Marshal.Copy(bytes, 0, input, bytes.Length);
        Require(rejectedHost.Invoke(MotionSuggestionProtocol.Start, input, bytes.Length, frames, 3, out _) ==
            MotionSuggestionProtocol.Ready, "Direct proposal request accepted for validation");
        int reply;
        var deadline = DateTime.UtcNow.AddSeconds(30);
        do
        {
            reply = rejectedHost.Invoke(MotionSuggestionProtocol.Poll, output, MotionSuggestionPromptUsage.Size, frames, 3, out _);
            if (reply == MotionSuggestionProtocol.Pending) Thread.Sleep(20);
        } while (reply == MotionSuggestionProtocol.Pending && DateTime.UtcNow < deadline);
        var usage = new byte[MotionSuggestionPromptUsage.Size];
        Marshal.Copy(output, usage, 0, usage.Length);
        Require(reply == MotionSuggestionProtocol.PromptTooLong && MotionSuggestionPromptUsage.Read(usage).Tokens == 101,
            "The host rejects an overlong prompt even if a caller bypasses the editor");
    }
    finally
    {
        Marshal.FreeHGlobal(input);
        Marshal.FreeHGlobal(output);
    }
}
Console.WriteLine("PASS motion suggestion request lifetime");

static void Require(bool passed, string description)
{
    if (!passed)
        throw new InvalidOperationException(description);
}
