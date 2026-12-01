namespace AvaAvaDance.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("-batchmode", StringComparer.OrdinalIgnoreCase))
            return EngineBridge.RunUnity();

        // Start Unity immediately on its STA thread so UnityPlayer load, D3D11 init,
        // and the splash screen overlap completely with WPF initialization.
        var bridge = new EngineBridge();
        bridge.StartEarly();

        var app = new App(bridge);
        app.InitializeComponent();
        return app.Run();
    }
}
