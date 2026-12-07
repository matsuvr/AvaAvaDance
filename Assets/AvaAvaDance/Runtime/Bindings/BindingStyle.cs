using System;
using System.Collections.Generic;
using System.Globalization;

namespace AvaAvaDance.Bindings
{
    internal enum DisplayStyle { Flex, None }
    internal enum Visibility { Visible, Hidden }
    internal enum WhiteSpace { NoWrap, Normal }
    internal enum Position { Relative, Absolute }
    internal enum FlexDirection { Column, Row }
    internal enum StyleKeyword { Auto }
    internal enum LengthUnit { Pixel, Percent }
    internal readonly struct Length
    {
        internal readonly float value;
        internal readonly LengthUnit unit;
        public Length(float value, LengthUnit unit) { this.value = value; this.unit = unit; }
    }
    internal readonly struct StyleLength
    {
        readonly string css;
        public StyleLength(StyleKeyword keyword) => css = keyword.ToString().ToLowerInvariant();
        public StyleLength(float pixels) => css = pixels.ToString("R", CultureInfo.InvariantCulture) + "px";
        StyleLength(Length value) => css = value.value.ToString("R", CultureInfo.InvariantCulture) +
            (value.unit == LengthUnit.Percent ? "%" : "px");
        public static implicit operator StyleLength(float value) => new(value);
        public static implicit operator StyleLength(Length value) => new(value);
        public override string ToString() => css ?? "auto";
    }
    internal sealed class BindingStyle
    {
        readonly Dictionary<string,string> declarations = new();
        public IEnumerable<KeyValuePair<string,string>> CssValues => declarations;
        public StyleLength width { set => declarations["width"] = value.ToString(); }
        public StyleLength height { set => declarations["height"] = value.ToString(); }
        public StyleLength maxWidth { set => declarations["max-width"] = value.ToString(); }
        public StyleLength minWidth { set => declarations["min-width"] = value.ToString(); }
        public StyleLength minHeight { set => declarations["min-height"] = value.ToString(); }
        public StyleLength left { set => declarations["left"] = value.ToString(); }
        public StyleLength right { set => declarations["right"] = value.ToString(); }
        public StyleLength top { set => declarations["top"] = value.ToString(); }
        public StyleLength bottom { set => declarations["bottom"] = value.ToString(); }
        public StyleLength marginTop { set => declarations["margin-top"] = value.ToString(); }
        public StyleLength paddingLeft { set => declarations["padding-left"] = value.ToString(); }
        public float flexGrow { set => declarations["flex-grow"] = value.ToString("R", CultureInfo.InvariantCulture); }
        public DisplayStyle display { get => Read("display", DisplayStyle.Flex); set => Set("display", value); }
        public Visibility visibility { get => Read("visibility", Visibility.Visible); set => Set("visibility", value); }
        public WhiteSpace whiteSpace { set => Set("white-space", value); }
        public Position position { set => Set("position", value); }
        public FlexDirection flexDirection { set => Set("flex-direction", value); }
        public string BackgroundColor { set => declarations["background-color"] = value; }
        public string FontWeight { set => declarations["font-weight"] = value; }
        T Read<T>(string key, T fallback) where T : struct => declarations.TryGetValue(key, out string value)
            && Enum.TryParse<T>(value, true, out var result) ? result : fallback;
        void Set<T>(string key, T value) where T : Enum => declarations[key] = value.ToString().ToLowerInvariant();
    }
}
