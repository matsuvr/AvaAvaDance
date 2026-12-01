using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        sealed class RibbonGlyph : WorkspaceNode
        {
            internal readonly string Key;
            internal RibbonGlyph(string key)
            {
                Key = key;
                pickingMode = PickingMode.Ignore;
                AddToClassList("ribbon-icon");
            }
        }

        static void RibbonIcon(Button button, string label)
        {
            button.text = "";
            button.Add(new RibbonGlyph(label));
            button.Add(new Label(label) { pickingMode = PickingMode.Ignore });
            button.tooltip = label;
        }
    }
}
