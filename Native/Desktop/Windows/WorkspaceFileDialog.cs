using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;

namespace AvaAvaDance.Desktop;

internal static unsafe class WorkspaceFileDialog
{
    internal static nint Callback => (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, int, nint, int, int>)&Choose;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Choose(nint caption, nint extensions, nint directory, int saving, nint destination, int capacity)
    {
        try
        {
            string title = Marshal.PtrToStringUni(caption) ?? "";
            string[] types = (Marshal.PtrToStringUni(extensions) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
            string initial = Marshal.PtrToStringUni(directory) ?? "";
            if (types.Length == 0 || capacity < 1 || destination == 0) return -1;
            var app = Application.Current;
            if (app == null || app.Dispatcher.HasShutdownStarted) return 0;
            string? path = app.Dispatcher.Invoke(() =>
            {
                FileDialog dialog = saving != 0 ? new SaveFileDialog() : new OpenFileDialog { CheckFileExists = true };
                var filters = types.Select(ext => $"{ext.ToUpperInvariant()} (*.{ext})|*.{ext}").ToList();
                if (types.Length > 1 && saving == 0)
                    filters.Insert(0, string.Join(", ", types) + "|" + string.Join(";", types.Select(ext => "*." + ext)));
                dialog.Filter = string.Join("|", filters);
                dialog.InitialDirectory = initial;
                dialog.DefaultExt = types[0];
                dialog.AddExtension = true;
                dialog.RestoreDirectory = true;
                var owner = app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? app.MainWindow;
                dialog.Title = WorkspaceLocale.For(owner?.Language.IetfLanguageTag).Message(title);
                return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
            });
            if (path == null) return 0;
            if (path.Length >= capacity) return -1;
            path.AsSpan().CopyTo(new Span<char>((void*)destination, capacity));
            return path.Length;
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.WriteLine(error);
            return -1;
        }
    }
}
