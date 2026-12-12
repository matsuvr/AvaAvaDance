using System.Collections.Generic;
using Microsoft.ML.OnnxRuntime;

namespace AvaAvaDance
{
    internal static class InferenceGpu
    {
        internal static void ConfigureDirectMl(SessionOptions options)
        {
            options.EnableMemoryPattern = false;
            options.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL;
            try
            {
                options.AppendExecutionProvider("DML", new Dictionary<string, string> {
                    ["device_filter"] = "gpu", ["performance_preference"] = "high_performance"
                });
            }
            catch (OnnxRuntimeException)
            {
                options.AppendExecutionProvider_DML();
            }
        }
    }
}
