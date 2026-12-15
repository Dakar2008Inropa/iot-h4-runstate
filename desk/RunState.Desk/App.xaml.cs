using System.Windows;
using RunState.Desk.Services;
using RunState.Desk.Simulation;

namespace RunState.Desk;

public partial class App : Application
{
    readonly VirtualFirmware _sim = new();
    SingleInstanceGuard? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Before VirtualFirmware binds :5180 — second instance must exit first.
        _singleInstance = new SingleInstanceGuard();
        if (!_singleInstance.TryAcquire())
        {
            Shutdown();
            return;
        }

        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        DeskPorts.Load();
        DeskRuntime.Simulator = _sim;
        try { _sim.Start(DeskPorts.SimPort); }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"VirtualFirmware failed to start on 127.0.0.1:{_sim.Port}:\n{ex.Message}",
                "RunState Desk",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        var placement = WindowPlacementStore.Load();
        var savedW = placement.Width > 0 ? placement.Width : 1280;
        var savedH = placement.Height > 0 ? placement.Height : 860;

        var splash = new SplashWindow();
        splash.PlaceNearSavedWindow(placement.Left, placement.Top, savedW, savedH);
        splash.SetProgress("Starting…", 10);
        splash.Show();
        splash.Dispatcher.Invoke(
            () => WindowScreenPlacement.PlaceSplashNearSavedWindow(
                splash, placement.Left, placement.Top, savedW, savedH),
            System.Windows.Threading.DispatcherPriority.Loaded);

        var main = new MainWindow();
        main.AttachSplash(splash);
        MainWindow = main;
        main.ShowActivated = false;
        main.ParkOffscreenForSplash();
        main.Show();

        _singleInstance.ActivationRequested += () =>
            main.Dispatcher.Invoke(main.BringToFront);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Process-mode Bridge dies with Desk; Windows service keeps running.
        BridgeHostService.StopProcessOnDeskExit();
        _sim.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
