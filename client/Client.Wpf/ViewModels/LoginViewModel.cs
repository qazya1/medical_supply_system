using System.Windows.Input;
using Client.Core;

namespace Client.Wpf;

public sealed class LoginViewModel : ViewModelBase
{
    private readonly AuthenticationManager _auth;
    private readonly MainViewModel _navigation;

    public LoginViewModel(AuthenticationManager auth, MainViewModel navigation)
    {
        _auth = auth;
        _navigation = navigation;
    }

    public string Login { get; set; } = "";
    public string? Error { get; set; }
    public bool IsBusy { get; set; }

    public ICommand LoginCommand => throw new NotImplementedException();

    private Task LoginAsync(string password) =>
        throw new NotImplementedException();
}
