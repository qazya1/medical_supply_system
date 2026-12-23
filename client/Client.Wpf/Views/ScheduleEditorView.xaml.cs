using System.Windows;
using System.Windows.Controls;

namespace Client.Wpf.Views;

public partial class ScheduleEditorView : UserControl
{
    public ScheduleEditorView() => InitializeComponent();

    private async void LoadEditor(object sender, RoutedEventArgs e)
    {
        if (DataContext is ScheduleEditorViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }
}
