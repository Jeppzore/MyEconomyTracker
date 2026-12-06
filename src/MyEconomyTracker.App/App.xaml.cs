using System.Windows;
using MyEconomyTracker.Storage;

namespace MyEconomyTracker.App;

public partial class App : Application
{
    private Mutex? _mutex;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Data"));
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
        _mutex = new Mutex(true, "Local\\MyEconomyTracker-" + hash, out var created);
        if (!created) { MessageBox.Show("This portable copy is already open. Switch to its existing window.", "My Economy Tracker"); Shutdown(); return; }
        try
        {
            var store = new TrackerStore(path);
            var window = new MainWindow(store);
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show("The app couldn't open its Data folder. Extract the whole ZIP into a writable folder. Existing data has been kept.\n\n" + ex.Message, "Couldn’t open tracker", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
    protected override void OnExit(ExitEventArgs e) { _mutex?.Dispose(); base.OnExit(e); }
}
