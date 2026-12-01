using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AvaAvaDance.Desktop;

public partial class App : Application
{
    private static readonly Lazy<ImageSource?> appIcon = new(() =>
    {
        try
        {
            var frame = BitmapFrame.Create(new Uri("pack://application:,,,/AvaAvaDance.ico", UriKind.Absolute));
            frame.Freeze();
            return frame;
        }
        catch
        {
            return null;
        }
    });

    internal static ImageSource? AppIcon => appIcon.Value;

    public App()
    {
        DispatcherUnhandledException += (_, e) => Console.Error.WriteLine(e.Exception);
    }

    protected override void OnStartup(StartupEventArgs args)
    {
        base.OnStartup(args);
        MainWindow = new StudioWindow(new EngineBridge());
        MainWindow.Show();
    }
}
