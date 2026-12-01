using System;
using System.Collections;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace AvaAvaDance
{
    internal static class DesktopCallbacks
    {
        // The host and Mono share a process, but own separate heaps. The native
        // functions borrow each buffer only for the duration of the call.
        internal static readonly bool Hosted = Environment.GetEnvironmentVariable("AVA_DESKTOP_PID") ==
            System.Diagnostics.Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture);

        internal static IntPtr Address(string name)
        {
            if (Hosted && long.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out long address)) return new IntPtr(address);
            return IntPtr.Zero;
        }

        internal static T Bind<T>(string name) where T : Delegate
        {
            var address = Address(name);
            if (address == IntPtr.Zero) throw new InvalidOperationException("Missing desktop callback " + name);
            return Marshal.GetDelegateForFunctionPointer<T>(address);
        }
    }

    public sealed partial class DanceApp
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int PollDesktop(IntPtr buffer, int capacity);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void PublishDesktop([In] byte[] bytes, int length);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void PresentDesktop([In] byte[] rgba, int width, int height,
            long document, long layout);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int CaptureDesktop(long request, int maxDimension, int windowId, long document, long layout,
            IntPtr destination, int capacity);

        internal static bool NativeDesktopActive => DesktopCallbacks.Hosted;
        DesktopDelivery desktopDelivery;
        PollDesktop pollDesktop;
        PublishDesktop publishDesktop;
        PresentDesktop presentDesktop;
        Coroutine desktopLoop;
        byte[] desktopInput = new byte[4096];
        byte[] desktopPixels;
        float desktopWidth, desktopHeight, desktopScale = 1;
        long readbackLayout, readbackDocument;
        AsyncGPUReadbackRequest readback;
        RenderTexture readbackSource;
        Texture2D syncReadback;
        bool readbackFailed;
        string publishedSnapshot;
        long publishedDocument = -1;

        long nextCapture;

        async Task<byte[]> CaptureNativeWorkspace(int maxDimension, int windowId)
        {
            long request = ++nextCapture, document = documentGeneration, layout = desktopDelivery.Layout;
            var capture = DesktopCallbacks.Bind<CaptureDesktop>("AVA_DESKTOP_CAPTURE");
            if (capture(request, maxDimension, windowId, document, layout, IntPtr.Zero, 0) < 0)
                throw new InvalidOperationException("Desktop capture could not start.");
            try
            {
                // Drawing a separate WPF window can require messages on the Unity STA.
                // Release that thread between polls, including during a camera readback.
                double deadline = Time.realtimeSinceStartupAsDouble + 15;
                while (true)
                {
                    await Task.Yield();
                    if (desktopDelivery == null || !desktopDelivery.AcceptFrame(layout, document, documentGeneration) ||
                        (windowId != 0 && !System.Linq.Enumerable.Any(DesktopPanels(), entry =>
                            entry.panel?.IsOpen == true && DesktopDelivery.AcceptWindow(windowId, McpId(entry.panel.Root)))))
                        throw new InvalidOperationException("The requested desktop view changed.");
                    int count = capture(request, 0, windowId, document, layout, IntPtr.Zero, 0);
                    if (count < 0) throw new InvalidOperationException("The WPF window could not be captured.");
                    if (count == 0)
                    {
                        if (Time.realtimeSinceStartupAsDouble >= deadline) throw new TimeoutException("WPF capture timed out.");
                        continue;
                    }
                    if (count > checked(maxDimension * maxDimension * 4 + 65536))
                        throw new InvalidOperationException("Invalid WPF image length.");
                    var bytes = new byte[count];
                    var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                    try
                    {
                        if (capture(request, 0, windowId, document, layout, pin.AddrOfPinnedObject(), count) != count)
                            throw new InvalidOperationException("WPF image copy failed.");
                        return bytes;
                    }
                    finally { pin.Free(); }
                }
            }
            finally { capture(request, -1, windowId, document, layout, IntPtr.Zero, 0); }
        }

        static bool TryParseInitialDesktopSize(out float width, out float height, out float scale)
        {
            width = height = scale = 0;
            string raw = Environment.GetEnvironmentVariable("AVA_DESKTOP_SIZE");
            if (string.IsNullOrEmpty(raw)) return false;
            var parts = raw.Split(',');
            if (parts.Length != 3) return false;
            if (!float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out width) ||
                !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out height) ||
                !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out scale)) return false;
            return width > 0 && height > 0 && width <= 32768 && height <= 32768 && float.IsFinite(scale) && scale > 0;
        }

        void StartNativeDesktop()
        {
            if (!NativeDesktopActive) return;
            publishDesktop = DesktopCallbacks.Bind<PublishDesktop>("AVA_DESKTOP_PUBLISH");
            pollDesktop = DesktopCallbacks.Bind<PollDesktop>("AVA_DESKTOP_POLL");
            presentDesktop = DesktopCallbacks.Bind<PresentDesktop>("AVA_DESKTOP_FRAME");
            desktopDelivery = new DesktopDelivery();
            // A hidden parent HWND can suppress automatic camera rendering. Drive
            // this camera explicitly at the point where its result is consumed.
            previewCamera.enabled = false;
            AcquireBackground();
            desktopLoop = StartCoroutine(PumpNativeDesktop());
        }

        void StopNativeDesktop()
        {
            if (desktopDelivery == null) return;
            desktopDelivery.Close();
            if (desktopLoop != null) StopCoroutine(desktopLoop);
            if (readbackSource != null)
            {
                readback.WaitForCompletion();
                RenderTexture.ReleaseTemporary(readbackSource);
                readbackSource = null;
            }
            if (syncReadback != null) Destroy(syncReadback);
            ReleaseBackground();
            desktopDelivery = null;
        }

        string PollDesktopMessage()
        {
            while (true)
            {
                var pin = GCHandle.Alloc(desktopInput, GCHandleType.Pinned);
                int length;
                try { length = pollDesktop(pin.AddrOfPinnedObject(), desktopInput.Length); }
                finally { pin.Free(); }
                if (length == 0) return null;
                if (length > 0 && length <= desktopInput.Length) return Encoding.UTF8.GetString(desktopInput, 0, length);
                if (length >= -desktopInput.Length || length < -4194304)
                    throw new InvalidOperationException("Invalid desktop event size: " + length);
                desktopInput = new byte[-length];
            }
        }

        void PublishDesktopJson(string json)
        {
            var utf8 = Encoding.UTF8.GetBytes(json);
            publishDesktop(utf8, utf8.Length);
        }

        void ProcessDesktopMessage(JObject message)
        {
            switch ((string)message["type"])
            {
                case "resize":
                    float w = (float)message["width"], h = (float)message["height"];
                    if (!(w > 0 && h > 0 && w <= 32768 && h <= 32768)) return;
                    float scale = (float?)message["scale"] ?? 1;
                    if (!float.IsFinite(scale) || scale <= 0) return;
                    if (w != desktopWidth || h != desktopHeight || scale != desktopScale)
                    {
                        desktopWidth = w;
                        desktopHeight = h;
                        desktopScale = scale;
                        desktopDelivery.Resize();
                        mainPanel.Resize(Mathf.RoundToInt(w), Mathf.RoundToInt(h));
                        ResizePreview();
                    }
                    return;
                case "geometry":
                    ApplyDesktopGeometry(message);
                    return;
                case "close":
                    if (modal == null && importDialog == null) Application.Quit();
                    return;
            }
            if (desktopDelivery.AcceptInput((long?)message["document"], documentGeneration))
                NativeDesktopAction(message);
        }

        IEnumerator PumpNativeDesktop()
        {
            double nextSnapshot = 0;
            var endOfFrame = new WaitForEndOfFrame();
            while (desktopDelivery.Open)
            {
                yield return endOfFrame;
                try
                {
                    bool input = false;
                    for (int i = 0; i < 64; i++)
                    {
                        string message = PollDesktopMessage();
                        if (message == null) break;
                        ProcessDesktopMessage(JObject.Parse(message));
                        input = true;
                    }
                    if (desktopWidth <= 0 || desktopHeight <= 0) continue;
                    if (input || publishedDocument != documentGeneration || Time.realtimeSinceStartupAsDouble >= nextSnapshot)
                    {
                        var snapshot = NativeDesktopSnapshot(desktopWidth, desktopHeight);
                        if (smokeWorkspaceSize is Vector2 smokeSize)
                            snapshot["smokeWorkspaceSize"] = new JArray(smokeSize.x, smokeSize.y);
                        snapshot["document"] = documentGeneration;
                        snapshot["layout"] = desktopDelivery.Layout;
                        string json = snapshot.ToString(Formatting.None);
                        if (json != publishedSnapshot)
                        {
                            PublishDesktopJson(json);
                            publishedSnapshot = json;
                            publishedDocument = documentGeneration;
                            ScheduleDeferredOfficialShaderRestore();
                        }
                        nextSnapshot = Time.realtimeSinceStartupAsDouble + 1.0 / 15;
                    }
                    PresentDesktopPreview();
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                    PublishDesktopJson(new JObject { ["error"] = ex.Message }.ToString(Formatting.None));
                }
            }
        }

        void PresentDesktopPreview()
        {
            if (readbackSource != null)
            {
                if (!readback.done) return;
                try
                {
                    readbackFailed = readback.hasError;
                    if (!readbackFailed && desktopDelivery.AcceptFrame(readbackLayout, readbackDocument, documentGeneration)
                        && previewTexture != null && previewTexture.width == readback.width && previewTexture.height == readback.height)
                        SendDesktopPixels(readback.GetData<byte>(), readback.width, readback.height);
                }
                finally
                {
                    RenderTexture.ReleaseTemporary(readbackSource);
                    readbackSource = null;
                }
            }
            if (previewTexture == null || !previewTexture.IsCreated() || exporting) return;
            int w = previewTexture.width, h = previewTexture.height;
            previewCamera.Render();
            // Resolve MSAA and decouple pending GPU work from viewport resize/destruction.
            var resolved = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            try
            {
                bool async = !readbackFailed && SystemInfo.supportsAsyncGPUReadback;
                // Unity's RGBA readback and ReadPixels start at the texture's
                // bottom row. WPF consumes top-down scanlines.
                Graphics.Blit(previewTexture, resolved, new Vector2(1, -1), new Vector2(0, 1));
                if (async)
                {
                    readback = AsyncGPUReadback.Request(resolved, 0, TextureFormat.RGBA32);
                    readbackSource = resolved;
                    readbackLayout = desktopDelivery.Layout;
                    readbackDocument = documentGeneration;
                    return;
                }
                if (syncReadback == null || syncReadback.width != w || syncReadback.height != h)
                {
                    if (syncReadback != null) Destroy(syncReadback);
                    syncReadback = new Texture2D(w, h, TextureFormat.RGBA32, false);
                }
                RenderTexture.active = resolved;
                syncReadback.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                SendDesktopPixels(syncReadback.GetRawTextureData<byte>(), w, h);
            }
            finally {
                RenderTexture.active = previous;
                if (readbackSource != resolved) RenderTexture.ReleaseTemporary(resolved);
            }
        }

        void SendDesktopPixels(Unity.Collections.NativeArray<byte> data, int w, int h)
        {
            if (desktopPixels == null || desktopPixels.Length != data.Length) desktopPixels = new byte[data.Length];
            data.CopyTo(desktopPixels);
            presentDesktop(desktopPixels, w, h, documentGeneration, desktopDelivery.Layout);
        }
    }
}
