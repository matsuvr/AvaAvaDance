using System;
using AvaAvaDance.Bindings;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        Toggle thumbnailToggle;
        MoviePreviewImage shotThumbnail;
        Texture2D thumbnailPixels;

        bool ShowShotGate => !exporting && !fullPreview && !WorkCameraVisible && cameraTrack != null &&
            previewCamera != null && previewCamera.targetTexture == previewTexture && movie.width > 0 && movie.height > 0;

        (float Width, float Height) ShotGateFraction => MovieOutputView.FrameFraction(previewCamera.aspect,
            MovieOutputView.Aspect(movie.width, movie.height));

        void BuildCameraGuides()
        {
            var guide = Box(viewport, "shot-gate", "shot-gate");
            guide.style.position = Position.Absolute;
            guide.style.left = guide.style.top = guide.style.right = guide.style.bottom = 0;
            guide.pickingMode = PickingMode.Ignore;
            plotData.Add(guide, () => {
                var data = new JObject { ["type"] = "gate" };
                if (!ShowShotGate) return data;
                var area = TraceSceneArea(new Rect(0, 0, 1, 1));
                var size = ShotGateFraction;
                data["rect"] = DesktopRect(new Rect(area.x + area.width * (1 - size.Width) / 2,
                    area.y + area.height * (1 - size.Height) / 2, area.width * size.Width, area.height * size.Height));
                data["scene"] = DesktopRect(area);
                return data;
            });
            shotThumbnail = new MoviePreviewImage { name = "shot-thumbnail", pickingMode = PickingMode.Ignore,
                tooltip = "出力プレビュー（現在のフレーム）" };
            shotThumbnail.style.position = Position.Absolute;
            shotThumbnail.style.right = 8;
            shotThumbnail.style.top = 36;
            shotThumbnail.style.display = DisplayStyle.None;
            viewport.Add(shotThumbnail);
            viewport.schedule.Execute(RefreshShotThumbnail).Every(350);
        }

        void RefreshShotThumbnail()
        {
            if (shotThumbnail == null) return;
            if (thumbnailToggle?.value != true || fullPreview || cameraTrack == null || previewTexture == null ||
                exporting || importing || modal != null || importDialog != null || renderMotionPreview != null)
            {
                shotThumbnail.style.display = DisplayStyle.None;
                shotThumbnail.Png = null;
                return;
            }
            try
            {
                var (w, h) = MovieOutputView.ThumbnailSize(movie.width, movie.height, 208, 126);
                shotThumbnail.Png = RenderMoviePreview(movie, w, h, ref thumbnailPixels);
                shotThumbnail.style.width = w;
                shotThumbnail.style.height = h;
                shotThumbnail.style.display = DisplayStyle.Flex;
            }
            catch (Exception ex)
            {
                thumbnailToggle.SetValueWithoutNotify(false);
                shotThumbnail.style.display = DisplayStyle.None;
                shotThumbnail.Png = null;
                status.text = "出力プレビュー失敗　" + ex.Message;
            }
        }
    }
}
