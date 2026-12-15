using System.Windows;
using System.Windows.Media;

namespace AvaAvaDance.Desktop;

internal static class WorkspaceRibbonIcon
{
    private static readonly Dictionary<string, DrawingImage> images = new();
    private static readonly Brush ink = new SolidColorBrush(Color.FromRgb(213, 219, 227));
    private static readonly Brush blue = new SolidColorBrush(Color.FromRgb(69, 121, 160));
    private static readonly Brush green = new SolidColorBrush(Color.FromRgb(55, 144, 118));
    private static readonly Brush gold = new SolidColorBrush(Color.FromRgb(167, 117, 71));

    internal static DrawingImage ImageFor(string label)
    {
        string key = label switch
        {
            "新規" => "new", "元に戻す" => "undo", "やり直し" => "redo",
            _ when label.Contains("保存") => "save",
            _ when label.Contains("読込") || label == "開く" => "open",
            _ when label == "登録" || label.Contains("選択") => "select",
            _ when label.Contains("列") => label.Contains("挿入") ? "insert" : "column",
            _ when label.Contains("コピー") || label.Contains("貼り") => "copy",
            _ when label.Contains("出力") => "output",
            _ when label.Contains("反転") => "mirror",
            _ when label.Contains("切り") => "cut",
            _ when label.Contains("ブック") || label == "追加・削除" => "bookmark",
            _ when label.Contains("ボーン") || label.Contains("IK") || label.Contains("握り") => "bone",
            _ => "tool"
        };
        bool contrast = SystemParameters.HighContrast;
        string cacheKey = contrast ? key + SystemColors.WindowTextColor + SystemColors.WindowColor : key;
        if (images.TryGetValue(cacheKey, out var image)) return image;
        var group = new DrawingGroup();
        using (var draw = group.Open())
        {
            draw.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 24, 24));
            var pen = new Pen(contrast ? SystemColors.WindowTextBrush : ink, 1.6);
            void Path(string data, Brush? fill = null) => draw.DrawGeometry(
                contrast && fill != null ? SystemColors.WindowBrush : fill, pen, Geometry.Parse(data));
            switch (key)
            {
                case "new":
                    Path("M5,2 H15 L20,7 V21 H5 Z", Brushes.White);
                    Path("M15,2 V7 H20 M8,13 H16 M12,9 V17"); break;
                case "undo": case "redo":
                    if (key == "redo") draw.PushTransform(new ScaleTransform(-1, 1, 12, 12));
                    Path("M2,10 L10,3 V7 H14 L19,10 21,14 V20 L18,16 15,13 10,12 V16 Z", key == "undo" ? blue : green);
                    if (key == "redo") draw.Pop();
                    break;
                case "save":
                    Path("M4,2 H21 V21 H4 Z", blue); Path("M7,3 H17 V8 H7 Z M7,12 H18 V19 H7 Z", Brushes.White); break;
                case "open":
                    Path("M2,7 L4,4 H11 L13,7 H22 L20,20 H3 Z", gold); Path("M10,14 L14,10 18,14"); break;
                case "select": Path("M2,12 L5,9 10,14 19,3 22,6 10,21 Z", green); break;
                case "column": case "insert":
                    Path("M3,3 H10 V21 H3 Z", Brushes.White); Path("M13,3 H20 V21 H13 Z", blue); Path("M6,12 H17");
                    if (key == "insert") Path("M12,7 V17");
                    break;
                case "copy":
                    Path("M3,3 H15 V17 H3 Z", Brushes.White); Path("M8,7 H20 V21 H8 Z", gold); Path("M11,12 H18 M11,16 H18"); break;
                case "output": Path("M2,3 H17 V17 H2 Z", blue); Path("M7,6 V14 L13,10 Z", Brushes.White); Path("M13,19 H21 L18,16"); break;
                case "mirror": Path("M2,18 L9,6 V18 Z", blue); Path("M14,18 V6 L21,18 Z", green); break;
                case "cut": Path("M3,3 L19,19 M20,3 L6,19"); break;
                case "bookmark": Path("M5,3 H19 V21 L12,16 5,21 Z", gold); break;
                case "bone": Path("M4,17 L7,13 H10 L15,7 V4 L18,2 22,5 21,8 18,9 11,17 10,21 6,22 Z", blue); break;
                default: Path("M3,16 L12,4 21,16 12,21 Z", blue); Path("M7,15 L12,8 17,15"); break;
            }
        }
        image = new DrawingImage(group);
        image.Freeze();
        images.Add(cacheKey, image);
        return image;
    }
}
