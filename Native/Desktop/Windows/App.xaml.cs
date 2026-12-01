using System.Windows;

namespace AvaAvaDance.Desktop;

public partial class App : Application
{
    private readonly EngineBridge bridge;

    public App() : this(new EngineBridge()) { }

    internal App(EngineBridge bridge)
    {
        this.bridge = bridge;
        DispatcherUnhandledException += (_, e) => Console.Error.WriteLine(e.Exception);
    }

    protected override void OnStartup(StartupEventArgs args)
    {
        base.OnStartup(args);
        MainWindow = new StudioWindow(bridge);
        MainWindow.Show();
    }
}
