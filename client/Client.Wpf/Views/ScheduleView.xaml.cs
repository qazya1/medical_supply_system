using System.Windows;
using System.Windows.Controls;

namespace Client.Wpf.Views;

public partial class ScheduleView : UserControl
{
    public ScheduleView() => InitializeComponent();

    private async void LoadSchedule(object sender, RoutedEventArgs e)
    {
        if (DataContext is ScheduleViewModel viewModel)
        {
            await viewModel.RefreshAsync();
        }
    }
}
