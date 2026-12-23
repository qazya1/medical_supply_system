using System.Windows.Input;
using Client.Core;

namespace Client.Wpf;

public sealed class ChangePasswordViewModel : ViewModelBase
{
    private readonly AuthenticationManager _auth;
    private readonly MainViewModel _navigation;
    private readonly CancellationToken _cancellationToken;
    private bool _isBusy;
    private string? _error;
    private bool _requiresLogin;

    public ChangePasswordViewModel(
        AuthenticationManager auth, MainViewModel navigation, CancellationToken cancellationToken)
    {
        _auth = auth;
        _navigation = navigation;
        _cancellationToken = cancellationToken;
        ChangePasswordCommand = new AsyncPasswordCommand(ChangePasswordAsync);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            _isBusy = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanSubmit));
        }
    }

    public string? Error
    {
        get => _error;
        private set
        {
            _error = value;
            OnPropertyChanged();
        }
    }

    public string Instruction =>
        "Введите новый пароль, отправьте запрос и нажмите физическую кнопку устройства в течение 30 секунд.";

    public bool CanSubmit => !IsBusy && !_requiresLogin;

    public ICommand ChangePasswordCommand { get; }

    public void BackToLogin()
    {
        if (!IsBusy)
        {
            _auth.CancelPasswordChange();
            _navigation.ShowLogin();
        }
    }

    private async Task ChangePasswordAsync(string password)
    {
        if (_requiresLogin)
        {
            return;
        }

        if (password.EnumerateRunes().Count() < 8)
        {
            Error = "Новый пароль должен содержать не менее 8 символов.";
            return;
        }

        IsBusy = true;
        Error = null;
        try
        {
            var result = await _auth.ChangePasswordAsync(password, _cancellationToken);
            if (_cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (result.Code == CommandAnswerCode.Success)
            {
                _navigation.ShowSchedule();
                return;
            }

            _requiresLogin = result.Code == CommandAnswerCode.InvalidToken;
            Error = result.Code switch
            {
                CommandAnswerCode.InvalidToken => "Срок первичного входа истёк. Вернитесь ко входу.",
                CommandAnswerCode.ConfirmationTimeout => "Кнопка не подтверждена вовремя. Повторите попытку.",
                CommandAnswerCode.InvalidData => "Новый пароль должен отличаться от заводского.",
                CommandAnswerCode.Busy => "Устройство занято. Повторите попытку позже.",
                _ => "Устройство отклонило смену пароля."
            };
        }
        catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            _requiresLogin = true;
            Error = "Результат смены пароля неизвестен. Вернитесь ко входу и попробуйте войти с новым паролем.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
