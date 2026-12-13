using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Ava.Extensions;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        readonly List<IFrameOverlay> frameOverlays = new List<IFrameOverlay>();
        OverlayCanvas overlayCanvas;
        OverlayCanvas CanvasForText => overlayCanvas ??= new OverlayCanvas();

        sealed partial class Extension : ISystemFontHost
        {
            public IReadOnlyList<string> InstalledFonts => app.CanvasForText.InstalledFonts;
        }

        void DrawFrameOverlays(Camera camera)
        {
            if (motionPreviewRender || camera != previewCamera || camera.targetTexture == null || frameOverlays.Count == 0) return;
            var canvas = CanvasForText;
            var target = camera.targetTexture;
            var area = TraceSceneArea(new Rect(0, 0, target.width, target.height));
            var gate = ShowShotGate ? ShotGateFraction : (Width: 1f, Height: 1f);
            canvas.Width = Mathf.Max(1, Mathf.RoundToInt(area.width * gate.Width));
            canvas.Height = Mathf.Max(1, Mathf.RoundToInt(area.height * gate.Height));
            float left = area.center.x - canvas.Width * .5f;
            float bottom = target.height - area.center.y - canvas.Height * .5f;
            GL.PushMatrix();
            try
            {
                GL.LoadPixelMatrix(-left, target.width - left, -bottom, target.height - bottom);
                foreach (var overlay in frameOverlays)
                {
                    try { overlay.Draw(canvas, evaluationTime, !playing && !exporting); }
                    catch (Exception ex) { Debug.LogException(ex); }
                }
            }
            finally { GL.PopMatrix(); canvas.ReleaseUnusedText(); }
        }

        sealed class OverlayCanvas : IFontOverlayCanvas, IDisposable
        {
            internal int Width, Height;
            readonly TextGenerator generator = new TextGenerator();
            readonly Dictionary<Font, Material> textMaterials = new();
            internal Material SceneTextMaterial(Font font)
            {
                if (!textMaterials.TryGetValue(font, out var material))
                {
                    material = new Material(Shader.Find("UI/Default"));
                    material.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
                    material.SetVector("_TextureSampleAdd", new Vector4(1, 1, 1, 0));
                    textMaterials.Add(font, material);
                }
                material.mainTexture = font.material.mainTexture;
                return material;
            }

            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            delegate IntPtr ListFonts();
            [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
            delegate IntPtr RenderText(string family, string text, int size, int wrap, out int width, out int height);

            readonly Font defaultFont = Resources.Load<Font>("MPLUS1p-Regular");
            readonly Dictionary<(string family, string text, int size, int wrap), Font> rendered = new();
            readonly HashSet<Font> used = new();
            RenderText renderText;
            IReadOnlyList<string> installedFonts;
            internal IReadOnlyList<string> InstalledFonts => installedFonts ??= ReadFonts();

            static IReadOnlyList<string> ReadFonts()
            {
                if (!NativeDesktopActive) return Array.Empty<string>();
                var names = DesktopCallbacks.Bind<ListFonts>("AVA_DESKTOP_FONTS")();
                if (names == IntPtr.Zero) return Array.Empty<string>();
                try { return Array.AsReadOnly(Marshal.PtrToStringUni(names).Split('\n')); }
                finally { Marshal.FreeCoTaskMem(names); }
            }

            internal Font ResolveFont(string family, ref string text, int size, int wrap)
            {
                if (string.IsNullOrEmpty(family)) return defaultFont;
                var key = (family, text, size, wrap);
                if (!rendered.TryGetValue(key, out var font))
                {
                    if (!InstalledFonts.Contains(family)) return defaultFont;
                    renderText ??= DesktopCallbacks.Bind<RenderText>("AVA_DESKTOP_RENDER_TEXT");
                    var pixels = renderText(family, text, size, wrap, out int w, out int h);
                    if (pixels == IntPtr.Zero) return defaultFont;
                    var texture = new Texture2D(w, h, TextureFormat.Alpha8, false) { wrapMode = TextureWrapMode.Clamp };
                    try { texture.LoadRawTextureData(pixels, w * h); }
                    finally { Marshal.FreeCoTaskMem(pixels); }
                    texture.Apply(false, true);
                    font = new Font { material = new Material(defaultFont.material) { mainTexture = texture } };
                    font.characterInfo = new[] { new CharacterInfo {
                        index = 'X', advance = w, minX = 0, maxX = w, minY = -h / 2, maxY = h - h / 2,
                        uvTopLeft = Vector2.zero, uvTopRight = Vector2.right, uvBottomLeft = Vector2.up, uvBottomRight = Vector2.one
                    } };
                    rendered.Add(key, font);
                }
                used.Add(font);
                text = "X";
                return font;
            }

            internal void ReleaseUnusedText()
            {
                if (used.Count != rendered.Count)
                {
                    foreach (var entry in rendered.Where(pair => !used.Contains(pair.Value)).ToArray())
                    {
                        var font = entry.Value;
                        if (textMaterials.Remove(font, out var scene)) Destroy(scene);
                        Destroy(font.material.mainTexture);
                        Destroy(font.material);
                        Destroy(font);
                        rendered.Remove(entry.Key);
                    }
                }
                used.Clear();
            }

            public void Text(string text, float x, float y, float size, uint color)
                => Text(text, x, y, size, color, null);

            public void Text(string text, float x, float y, float size, uint color, string fontName)
            {
                if (string.IsNullOrEmpty(text) || (color & 255) == 0 || size <= 0) return;
                float pixelHeight = Mathf.Max(1, size * Height);
                int rasterSize = Mathf.Clamp(Mathf.RoundToInt(pixelHeight), 1, 256);
                float scale = pixelHeight / rasterSize;
                var font = ResolveFont(fontName, ref text, rasterSize, Mathf.RoundToInt(Width * .96f / scale));
                var settings = new TextGenerationSettings
                {
                    font = font, fontSize = font == defaultFont ? rasterSize : 0,
                    color = Color.white, scaleFactor = 1, lineSpacing = 1,
                    textAnchor = TextAnchor.MiddleCenter, pivot = new Vector2(.5f, .5f),
                    generationExtents = new Vector2(Width * .96f, Height) / scale,
                    horizontalOverflow = HorizontalWrapMode.Wrap, verticalOverflow = VerticalWrapMode.Overflow
                };
                if (!generator.Populate(text, settings) || !font.material.SetPass(0)) return;
                var vertices = generator.verts;
                var tint = new Color32((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color);
                float cx = x * Width, cy = (1 - y) * Height;
                GL.Begin(GL.QUADS);
                GL.Color(tint);
                for (int i = 0; i < vertices.Count; i++)
                {
                    var v = vertices[i];
                    GL.TexCoord2(v.uv0.x, v.uv0.y);
                    GL.Vertex3(cx + v.position.x * scale, cy + v.position.y * scale, 0);
                }
                GL.End();
            }

            public void Dispose()
            {
                ((IDisposable)generator).Dispose();
                used.Clear();
                ReleaseUnusedText();
                foreach (var material in textMaterials.Values) Destroy(material);
            }
        }
    }
}
