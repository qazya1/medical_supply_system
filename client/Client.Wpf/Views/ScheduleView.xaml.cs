using System.Windows;
using System.Windows.Controls;

namespace Client.Wpf.Views;

public partial class ScheduleView : UserControl
{
    public ScheduleView() => InitializeComponent();

    private async void Logout(object sender, RoutedEventArgs e)
    {
        if (DataContext is ScheduleViewModel viewModel && sender is Button button)
        {
            button.IsEnabled = false;
            try
            {
                await viewModel.LogoutAsync();
            }
            finally
            {
                button.IsEnabled = true;
            }
        }
    }
}
