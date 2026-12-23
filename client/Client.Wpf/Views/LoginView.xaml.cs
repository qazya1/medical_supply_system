using System.Windows;
using System.Windows.Controls;

namespace Client.Wpf.Views;

public partial class LoginView : UserControl
{
    public LoginView() => InitializeComponent();

    private void Submit(object sender, RoutedEventArgs e)
    {
        if (DataContext is LoginViewModel viewModel && viewModel.LoginCommand.CanExecute(null))
        {
            var password = PasswordInput.Password;
            PasswordInput.Clear();
            viewModel.LoginCommand.Execute(password);
        }
    }
}
