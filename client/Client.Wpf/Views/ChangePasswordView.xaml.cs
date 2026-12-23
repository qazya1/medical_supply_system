using System.Windows;
using System.Windows.Controls;

namespace Client.Wpf.Views;

public partial class ChangePasswordView : UserControl
{
    public ChangePasswordView() => InitializeComponent();

    private void Submit(object sender, RoutedEventArgs e)
    {
        if (DataContext is ChangePasswordViewModel viewModel
            && viewModel.CanSubmit && viewModel.ChangePasswordCommand.CanExecute(null))
        {
            var password = PasswordInput.Password;
            PasswordInput.Clear();
            viewModel.ChangePasswordCommand.Execute(password);
        }
    }

    private void GoBack(object sender, RoutedEventArgs e)
    {
        PasswordInput.Clear();
        if (DataContext is ChangePasswordViewModel viewModel)
        {
            viewModel.BackToLogin();
        }
    }
}
