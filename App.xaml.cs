using System.Threading;
using System.Windows;
using LkickBridge.Services;
using WpfApplication = System.Windows.Application;
using WpfMessageBox = System.Windows.MessageBox;

namespace LkickBridge;

public partial class App : WpfApplication
{
    private Mutex? _singleInstanceMutex;
    private BridgeCoordinator? _coordinator;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, exArgs) =>
        {
            WpfMessageBox.Show(
                $"Lỗi không mong muốn:\n{exArgs.Exception.Message}",
                "LKICK IO4 Bridge",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            exArgs.Handled = true;
        };

        _singleInstanceMutex = new Mutex(true, "Local\\LkickBridge_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            WpfMessageBox.Show(
                "LKICK IO4 Bridge đang chạy rồi (hãy kiểm tra icon ở System Tray góc phải thanh tác vụ).",
                "LKICK IO4 Bridge",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _coordinator = new BridgeCoordinator();
        _mainWindow = new MainWindow(_coordinator);
        MainWindow = _mainWindow;

        _coordinator.Start();
        _mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _coordinator?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
