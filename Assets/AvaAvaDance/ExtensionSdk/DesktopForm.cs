using System;
using System.Collections.Generic;

namespace Ava.Extensions
{
    public interface IDesktopFormHost
    {
        bool SupportsDesktopForms { get; }
        IDisposable OpenForm(DesktopForm form);
        void ConfirmForm(string title, string message, Action accept);
        string PickFile(string title, string extension, bool save);
    }

    public sealed class DesktopForm
    {
        public string Name, Title;
        public int Width, Height;
        public long Revision, Activation;
        public readonly List<DesktopFormControl> Controls = new List<DesktopFormControl>();
        public Action<int, int> Layout;
        public Action<int, string, string, int> Input;
        public Action<string> DropFile;
        public Action Closed;
    }

    public sealed class DesktopFormControl
    {
        public int Id, X, Y, Width, Height, MaxLength;
        public string Kind, Name, Text = "", AccessibleName;
        public bool Enabled = true, Hit = true;
        public bool Checked, ReadOnly;
        public string[] Choices, ChoiceLabels;
    }
}
