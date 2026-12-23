using Client.Core;

namespace Client.Wpf;

public sealed class MainViewModel : ViewModelBase
{
    private readonly AuthenticationManager _auth;
    private readonly CancellationToken _cancellationToken;

    private readonly ScheduleManager _schedule;
    private readonly LoadingManager _loading;
    private readonly StatisticsManager _statistics;

    public MainViewModel(
        AuthenticationManager auth,
        ScheduleManager schedule,
        LoadingManager loading,
        StatisticsManager statistics,
        CancellationToken cancellationToken)
    {
        _auth = auth;
        _schedule = schedule;
        _loading = loading;
        _statistics = statistics;
        _cancellationToken = cancellationToken;
    }

    public ViewModelBase? CurrentViewModel { get; private set; }

    public void ShowLogin() => NavigateTo(new LoginViewModel(_auth, this, _cancellationToken));

    public void ShowChangePassword() =>
        NavigateTo(new ChangePasswordViewModel(_auth, this, _cancellationToken));

    public void ShowSchedule() => NavigateTo(new ScheduleViewModel(_schedule, _loading, this));

    public void ShowScheduleEditor(Schedule draft, bool hasSavedDraft) =>
        NavigateTo(new ScheduleEditorViewModel(_schedule, this, draft, hasSavedDraft));

    public async Task LogoutAsync()
    {
        await _auth.LogoutAsync();
        if (!_cancellationToken.IsCancellationRequested)
        {
            ShowLogin();
        }
    }

    public void ShowLoading() =>
        throw new NotImplementedException();

    public void ShowStatistics() =>
        throw new NotImplementedException();

    public void NavigateTo(ViewModelBase viewModel)
    {
        CurrentViewModel = viewModel;
        OnPropertyChanged(nameof(CurrentViewModel));
    }
}
