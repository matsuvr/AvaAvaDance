namespace AvaAvaDance.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("-batchmode", StringComparer.OrdinalIgnoreCase))
            return EngineBridge.RunUnity();

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
