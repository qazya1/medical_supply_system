using System.Windows.Input;

namespace Client.Wpf;

internal sealed class AsyncPasswordCommand : ICommand
{
    private readonly Func<string, Task> _execute;
    private bool _running;

    public AsyncPasswordCommand(Func<string, Task> execute)
    {
        _execute = execute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => !_running;

    public async void Execute(object? parameter)
    {
        if (_running || parameter is not string password)
        {
            return;
        }

        _running = true;
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            await _execute(password);
        }
        finally
        {
            _running = false;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
