using System.Windows;
using System.Windows.Controls;

namespace Client.Wpf.Views;

public partial class StatisticsView : UserControl
{
    public StatisticsView() => InitializeComponent();

    private async void LoadStatistics(object sender, RoutedEventArgs e)
    {
        if (DataContext is StatisticsViewModel viewModel)
        {
            await viewModel.RefreshAsync();
        }
    }
}
