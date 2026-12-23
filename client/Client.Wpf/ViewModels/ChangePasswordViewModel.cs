using System.Windows.Input;
using Client.Core;

namespace Client.Wpf;

public sealed class ChangePasswordViewModel : ViewModelBase
{
    private readonly AuthenticationManager _auth;
    private readonly MainViewModel _navigation;

    public ChangePasswordViewModel(AuthenticationManager auth, MainViewModel navigation)
    {
        _auth = auth;
        _navigation = navigation;
    }

    public bool IsBusy { get; set; }
    public string Instruction { get; set; } = "";

    public ICommand ChangePasswordCommand => throw new NotImplementedException();

    private Task ChangePasswordAsync(string password) =>
        throw new NotImplementedException();
}
