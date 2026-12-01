using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AvaAvaDance.Desktop;

internal sealed partial class WorkspaceView
{
    internal BitmapSource Capture(int maxDimension)
    {
        stage.UpdateLayout();
        if (stage.ActualWidth <= 0 || stage.ActualHeight <= 0)
            throw new InvalidOperationException("Window is unavailable.");
        double scale = Math.Min(VisualTreeHelper.GetDpi(stage).DpiScaleX,
            maxDimension / Math.Max(stage.ActualWidth, stage.ActualHeight));
        int width = Math.Max(1, (int)Math.Round(stage.ActualWidth * scale));
        int height = Math.Max(1, (int)Math.Round(stage.ActualHeight * scale));
        var image = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        image.Render(stage);

        // WPF hosts menus and combo lists in separate presentation sources.
        // Draw the visible popups belonging to this workspace in client coordinates.
        var overlay = new DrawingVisual();
        using (var drawing = overlay.RenderOpen())
        {
            void Draw(UIElement? element)
            {
                if (element == null || !element.IsVisible || PresentationSource.FromVisual(element) == null) return;
                var local = stage.PointFromScreen(element.PointToScreen(new Point()));
                drawing.DrawRectangle(new VisualBrush(element), null, new Rect(local, element.RenderSize));
            }
            void DrawSubmenus(ItemsControl owner)
            {
                foreach (var entry in owner.Items.OfType<MenuItem>().Where(item => item.IsSubmenuOpen))
                {
                    if (entry.Template?.FindName("PART_Popup", entry) is Popup submenu)
                        Draw(submenu.Child);
                    DrawSubmenus(entry);
                }
            }
            foreach (var field in items.Values.Select(item => item.Element).OfType<ComboBox>())
                if (field.IsDropDownOpen && field.Template?.FindName("PART_Popup", field) is Popup list)
                    Draw(list.Child);
            foreach (var menu in new[] { commandMenu, popup })
            {
                if (menu?.IsOpen != true) continue;
                Draw(menu);
                DrawSubmenus(menu);
            }
        }
        image.Render(overlay);
        return image;
    }
}
