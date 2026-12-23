using System.Windows;
using System.Windows.Controls;

namespace Client.Wpf.Views;

public partial class LoadingView : UserControl
{
    public LoadingView() => InitializeComponent();

    private async void LoadProgress(object sender, RoutedEventArgs e)
    {
        if (DataContext is LoadingViewModel viewModel)
        {
            await viewModel.RefreshAsync();
        }
    }
}
