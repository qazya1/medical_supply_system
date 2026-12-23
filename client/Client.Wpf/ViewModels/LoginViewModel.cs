using System.Windows.Input;
using Client.Core;

namespace Client.Wpf;

public sealed class LoginViewModel : ViewModelBase
{
    private readonly AuthenticationManager _auth;
    private readonly MainViewModel _navigation;
    private readonly CancellationToken _cancellationToken;
    private string? _error;
    private bool _isBusy;

    public LoginViewModel(
        AuthenticationManager auth, MainViewModel navigation, CancellationToken cancellationToken)
    {
        _auth = auth;
        _navigation = navigation;
        _cancellationToken = cancellationToken;
        LoginCommand = new AsyncPasswordCommand(LoginAsync);
    }

    public string Login { get; set; } = "";

    public string? Error
    {
        get => _error;
        private set
        {
            _error = value;
            OnPropertyChanged();
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            _isBusy = value;
            OnPropertyChanged();
        }
    }

    public ICommand LoginCommand { get; }

    private async Task LoginAsync(string password)
    {
        if (string.IsNullOrWhiteSpace(Login) || password.Length == 0)
        {
            Error = "Введите логин и пароль.";
            return;
        }

        IsBusy = true;
        Error = null;
        try
        {
            var result = await _auth.LoginAsync(Login, password, _cancellationToken);
            if (_cancellationToken.IsCancellationRequested)
            {
                return;
            }

            switch (result.Code)
            {
                case CommandAnswerCode.Success:
                    _navigation.ShowSchedule();
                    break;
                case CommandAnswerCode.PasswordChangeRequired:
                    _navigation.ShowChangePassword();
                    break;
                default:
                    Error = result.Code switch
                    {
                        CommandAnswerCode.InvalidCredentials => "Неверный логин или пароль.",
                        CommandAnswerCode.Busy => "Устройство занято. Повторите вход позже.",
                        _ => "Устройство отклонило вход."
                    };
                    break;
            }
        }
        catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            Error = "Не удалось завершить вход. Проверьте подключение и повторите попытку.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
