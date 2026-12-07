using System;

namespace AvaAvaDance
{
    internal enum MovieBackdrop { Solid, Gradient, Image, Video }

    internal static class MovieOutputView
    {
        internal static (MovieBackdrop Kind, bool Black) Backdrop(bool output, bool black,
            bool showImage, bool hasImage, bool showVideo, bool hasVideo)
        {
            if (showVideo && hasVideo) return (MovieBackdrop.Video, black);
            if (showImage && hasImage) return (MovieBackdrop.Image, black);
            return (output || black ? MovieBackdrop.Solid : MovieBackdrop.Gradient, black);
        }

        internal static bool GridVisible(bool output, bool grid) => !output && grid;

        internal static float Aspect(int width, int height) => (float)width / height;

        internal static string Ratio(int width, int height)
        {
            if (width < 1 || height < 1) return "";
            int a = width, b = height;
            while (b > 0) (a, b) = (b, a % b);
            return (width / a) + ":" + (height / a);
        }

        internal static (float Width, float Height) FrameFraction(float viewportAspect, float outputAspect)
            => (Math.Min(1, outputAspect / viewportAspect), Math.Min(1, viewportAspect / outputAspect));

        internal static (int Width, int Height) ThumbnailSize(int width, int height, int maxWidth = 480, int maxHeight = 270)
        {
            float scale = Math.Min(1f, Math.Min((float)maxWidth / width, (float)maxHeight / height));
            return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
        }
    }
}
