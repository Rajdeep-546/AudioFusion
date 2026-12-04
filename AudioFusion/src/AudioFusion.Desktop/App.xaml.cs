using Microsoft.UI.Xaml;
namespace AudioFusion;
public partial class App : Application
{
    private Window? window;
    public App() => InitializeComponent();
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _ = Task.Run(BluetoothCodecDiagnosticsService.PruneExpiredTraces);
        window = new MainWindow();
        window.Activate();
    }
}

