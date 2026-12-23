using System.Windows.Input;
using Client.Core;

namespace Client.Wpf;

public sealed class LoadingViewModel : ViewModelBase
{
    private readonly LoadingManager _manager;

    public LoadingViewModel(LoadingManager manager)
    {
        _manager = manager;
    }

    public LoadingProgress? Progress { get; private set; }
    public bool IsBusy { get; set; }

    public ICommand CompleteCommand => throw new NotImplementedException();

    public ICommand CancelCommand => throw new NotImplementedException();

    public Task RefreshAsync() =>
        throw new NotImplementedException();

    private Task SelectEntryAsync(long entryId) =>
        throw new NotImplementedException();

    private Task ConfirmLoadedAsync(long entryId) =>
        throw new NotImplementedException();
}
