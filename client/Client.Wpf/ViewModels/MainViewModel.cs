using Client.Core;

namespace Client.Wpf;

public sealed class MainViewModel : ViewModelBase
{
    private readonly AuthenticationManager _auth;

    public MainViewModel(AuthenticationManager auth)
    {
        _auth = auth;
    }

    public ViewModelBase? CurrentViewModel { get; private set; }

    public void ShowLogin() =>
        throw new NotImplementedException();

    public void ShowChangePassword() =>
        throw new NotImplementedException();

    public void ShowSchedule() =>
        throw new NotImplementedException();

    public void ShowLoading() =>
        throw new NotImplementedException();

    public void ShowStatistics() =>
        throw new NotImplementedException();

    public void NavigateTo(ViewModelBase viewModel) =>
        throw new NotImplementedException();
}
