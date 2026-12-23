using Client.Core;

namespace Client.Wpf;

public sealed class MainViewModel : ViewModelBase
{
    private readonly AuthenticationManager _auth;

    private readonly ScheduleManager _schedule;
    private readonly LoadingManager _loading;
    private readonly StatisticsManager _statistics;

    public MainViewModel(
        AuthenticationManager auth,
        ScheduleManager schedule,
        LoadingManager loading,
        StatisticsManager statistics)
    {
        _auth = auth;
        _schedule = schedule;
        _loading = loading;
        _statistics = statistics;
    }

    public ViewModelBase? CurrentViewModel { get; private set; }

    public void ShowLogin() => NavigateTo(new LoginViewModel(_auth, this));

    public void ShowChangePassword() =>
        throw new NotImplementedException();

    public void ShowSchedule() => NavigateTo(new ScheduleViewModel(_schedule, _loading, this));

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
