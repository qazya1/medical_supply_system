using System.Windows.Input;
using Client.Core;

namespace Client.Wpf;

public sealed class ScheduleViewModel : ViewModelBase
{
    private readonly ScheduleManager _manager;
    private readonly LoadingManager _loadingManager;
    private readonly MainViewModel _navigation;

    public ScheduleViewModel(ScheduleManager manager, LoadingManager loadingManager, MainViewModel navigation)
    {
        _manager = manager;
        _loadingManager = loadingManager;
        _navigation = navigation;
    }

    public Schedule? Schedule { get; private set; }

    public string? LogoutError { get; private set; }

    public async Task LogoutAsync()
    {
        try
        {
            await _navigation.LogoutAsync();
        }
        catch (Exception)
        {
            LogoutError = "Не удалось удалить сохранённую сессию. Повторите выход.";
            OnPropertyChanged(nameof(LogoutError));
        }
    }

    public ICommand OpenEditorCommand => throw new NotImplementedException();

    public ICommand InstallCommand => throw new NotImplementedException();

    public Task RefreshAsync() =>
        throw new NotImplementedException();

    private Task UpdateActualStatusAsync(long entryId, ActualIntakeStatus status) =>
        throw new NotImplementedException();
}
