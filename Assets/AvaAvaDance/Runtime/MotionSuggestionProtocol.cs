namespace AvaAvaDance
{
    internal static class MotionSuggestionProtocol
    {
        internal const string Callback = "AVA_DESKTOP_MOTION_SUGGESTION";
        internal const int Start = 0, Poll = 1, Cancel = 2, CheckPrompt = 3, StartCpu = 4;
        internal const int Unavailable = int.MinValue, Pending = 0, Ready = 1, PromptTooLong = 2;
        internal const int Fps = 30, MinFrames = 1, MaxFrames = 8 * Fps, Steps = 100;
        internal const int RestValues = 30 * 3, FrameValues = 3 + 30 * 6 + 4, MaxPromptBytes = 8192;
        internal const int JapaneseCharacters = 100, PromptTokens = 100, ModelTokens = 128;
        internal static int ResultValues(int frames) => RestValues + frames * FrameValues;
    }

    internal readonly struct MotionSuggestionPromptUsage
    {
        internal const int Size = 4 * sizeof(int);
        internal readonly bool Japanese;
        internal readonly int Characters, Tokens, TotalTokens;

        internal MotionSuggestionPromptUsage(bool japanese, int characters, int tokens, int totalTokens)
        {
            Japanese = japanese;
            Characters = characters;
            Tokens = tokens;
            TotalTokens = totalTokens;
        }

        internal bool WithinInputLimit => Japanese ? Characters <= MotionSuggestionProtocol.JapaneseCharacters :
            Tokens <= MotionSuggestionProtocol.PromptTokens;
        internal bool Fits => WithinInputLimit && TotalTokens <= MotionSuggestionProtocol.ModelTokens;

        internal static MotionSuggestionPromptUsage Read(byte[] bytes) => new MotionSuggestionPromptUsage(
            System.BitConverter.ToInt32(bytes, 0) != 0, System.BitConverter.ToInt32(bytes, 4),
            System.BitConverter.ToInt32(bytes, 8), System.BitConverter.ToInt32(bytes, 12));
    }
}
