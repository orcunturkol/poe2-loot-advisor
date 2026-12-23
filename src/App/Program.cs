using Velopack;

namespace LootAdvisor.App;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Velopack must run first: install, update and uninstall start the exe with special arguments and stop here.
        // A downloaded update is applied here at the next start.
        VelopackApp.Build().Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
