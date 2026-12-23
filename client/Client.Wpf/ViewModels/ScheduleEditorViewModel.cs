using System.Windows.Input;
using Client.Core;

namespace Client.Wpf;

public sealed class ScheduleEditorViewModel : ViewModelBase
{
    private readonly ScheduleManager _manager;

    public ScheduleEditorViewModel(ScheduleManager manager)
    {
        _manager = manager;
    }

    public Schedule Draft { get; set; } = new();

    public ICommand SaveCommand => throw new NotImplementedException();

    public ICommand ApplyTemplateCommand => throw new NotImplementedException();

    private Task SaveAsync() =>
        throw new NotImplementedException();

    private Task ApplyTemplateAsync() =>
        throw new NotImplementedException();
}
