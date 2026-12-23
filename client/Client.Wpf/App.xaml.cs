using System.Windows;

namespace Client.Wpf;

public partial class App : Application
{
    private CancellationTokenSource? _pollingCancellation;
    private Task? _pollingTask;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        throw new NotImplementedException();
    }

    protected override void OnExit(ExitEventArgs e) => base.OnExit(e);

    private void BuildServices() => throw new NotImplementedException();

    private void StartPolling() => throw new NotImplementedException();

    private Task StopPollingAsync() => throw new NotImplementedException();
}
