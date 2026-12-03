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

        internal static (int Width, int Height) ThumbnailSize(int width, int height)
        {
            float scale = Math.Min(1f, Math.Min(480f / width, 270f / height));
            return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
        }
    }
}
