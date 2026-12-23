using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Client.Core;

namespace Client.Wpf;

public sealed class ScheduleEditorViewModel : ViewModelBase
{
    private readonly ScheduleManager _manager;
    private readonly MainViewModel _navigation;
    private long _draftId;
    private bool _hasSavedDraft;
    private bool _hasChanges;
    private int? _cellCount;
    private EditableScheduleEntry? _selectedEntry;
    private bool _isIdle = true;
    private string? _message;

    public ScheduleEditorViewModel(
        ScheduleManager manager, MainViewModel navigation, Schedule draft, bool hasSavedDraft)
    {
        _manager = manager;
        _navigation = navigation;
        _hasSavedDraft = hasSavedDraft;
        LoadDraft(draft);
        Items.CollectionChanged += (_, _) =>
        {
            _hasChanges = true;
            OnPropertyChanged(nameof(Capacity));
        };
        SaveCommand = new AsyncCommand(_ => RunAsync(SaveAsync, "Не удалось сохранить черновик."));
        ApplyTemplateCommand = new AsyncCommand(_ => RunAsync(ApplyTemplateAsync, "Не удалось применить шаблон."));
        DeleteTemplateCommand = new AsyncCommand(_ => RunAsync(DeleteTemplateAsync, "Не удалось удалить шаблон."));
        AddEntryCommand = new AsyncCommand(_ => Edit(AddEntry));
        RemoveEntryCommand = new AsyncCommand(_ => Edit(RemoveEntry));
        AddDoseCommand = new AsyncCommand(_ => Edit(AddDose));
        RemoveDoseCommand = new AsyncCommand(_ => Edit(RemoveDose));
        ClearCommand = new AsyncCommand(_ => Edit(Clear));
        BackCommand = new AsyncCommand(_ => Edit(_navigation.ShowSchedule));
    }

    public ObservableCollection<EditableScheduleEntry> Items { get; } = [];

    public EditableScheduleEntry? SelectedEntry
    {
        get => _selectedEntry;
        set
        {
            _selectedEntry = value;
            OnPropertyChanged();
        }
    }

    public EditableScheduleEntry.EditableDose? SelectedDose { get; set; }

    public IReadOnlyList<ScheduleTemplate> Templates { get; private set; } = [];

    public ScheduleTemplate? SelectedTemplate { get; set; }

    public DateTime? StartDate { get; set; }

    public IReadOnlyList<string> SavedPlan { get; private set; } = [];

    public string Capacity => _cellCount is > 0
        ? $"Порций: {Items.Count} из {_cellCount} ячеек"
        : $"Порций: {Items.Count}. Число ячеек неизвестно.";

    public bool IsIdle
    {
        get => _isIdle;
        private set
        {
            _isIdle = value;
            OnPropertyChanged();
        }
    }

    public string? Message
    {
        get => _message;
        private set
        {
            _message = value;
            OnPropertyChanged();
        }
    }

    public ICommand SaveCommand { get; }
    public ICommand ApplyTemplateCommand { get; }
    public ICommand DeleteTemplateCommand { get; }
    public ICommand AddEntryCommand { get; }
    public ICommand RemoveEntryCommand { get; }
    public ICommand AddDoseCommand { get; }
    public ICommand RemoveDoseCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand BackCommand { get; }

    public Task InitializeAsync() => RunAsync(async () =>
    {
        _cellCount = await _manager.GetCellCountAsync();
        OnPropertyChanged(nameof(Capacity));
        await LoadTemplatesAsync();
    }, "Не удалось получить настройки и шаблоны.");

    private async Task SaveAsync()
    {
        var id = await _manager.SaveScheduleAndPlanAsync(BuildDraft());
        _draftId = id;
        _hasSavedDraft = true;
        _hasChanges = false;
        Message = "Черновик и локальный план загрузки сохранены.";
        try
        {
            var saved = await _manager.GetDraftAsync();
            if (saved?.Id == id)
            {
                LoadDraft(saved);
            }
        }
        catch (Exception)
        {
            Message = "Черновик сохранён. Чтобы перечитать план загрузки, заново откройте редактор.";
        }
    }

    private Schedule BuildDraft()
    {
        var draft = new Schedule { Id = _draftId, Status = ScheduleLifecycle.Draft };
        for (var index = 0; index < Items.Count; index++)
        {
            var item = Items[index];
            if (item.Date is not { } date ||
                !TimeOnly.TryParseExact(item.Time.Trim(), ["HH:mm", "HH:mm:ss"],
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                throw new InvalidOperationException($"Порция {index + 1}: выберите дату и укажите время в формате ЧЧ:ММ.");
            }

            var entry = new ScheduleEntry { AppointmentTime = DateOnly.FromDateTime(date).ToDateTime(time) };
            foreach (var dose in item.Doses)
            {
                if (!int.TryParse(dose.Quantity, NumberStyles.Integer, CultureInfo.InvariantCulture, out var quantity))
                {
                    throw new InvalidOperationException($"Порция {index + 1}: количество таблеток должно быть целым числом.");
                }

                entry.Doses.Add(new MedicationDose(dose.Name, quantity));
            }

            draft.Entries.Add(entry);
        }

        return draft;
    }

    private void LoadDraft(Schedule draft)
    {
        _draftId = draft.Id;
        Items.Clear();
        foreach (var entry in draft.Entries)
        {
            Items.Add(new EditableScheduleEntry(entry));
        }

        SelectedEntry = Items.FirstOrDefault();
        SavedPlan = draft.Entries.Where(entry => entry.CellId is not null)
            .Select(entry => $"Ячейка {entry.CellId} · {entry.AppointmentTime:dd.MM.yyyy HH:mm:ss} · " +
                string.Join(", ", entry.Doses.Select(dose => $"{dose.Name} × {dose.TabletCount}"))).ToArray();
        _hasChanges = false;
        OnPropertyChanged(nameof(SavedPlan));
        OnPropertyChanged(nameof(Capacity));
    }

    private async Task ApplyTemplateAsync()
    {
        if (SelectedTemplate is not { } template || StartDate is not { } date)
        {
            Message = "Выберите шаблон и дату начала.";
            return;
        }

        if ((_hasSavedDraft || _hasChanges || Items.Count != 0) &&
            MessageBox.Show("Заменить содержимое редактора? Сохранённый черновик изменится только при сохранении.",
                "Применить шаблон", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        var replacement = await _manager.ApplyTemplateAsync(template.Id, DateTime.SpecifyKind(date, DateTimeKind.Unspecified));
        LoadDraft(replacement);
        _hasChanges = true;
        Message = "Шаблон применён к редактируемой копии.";
    }

    private async Task DeleteTemplateAsync()
    {
        if (SelectedTemplate is not { } template)
        {
            Message = "Выберите шаблон.";
            return;
        }

        if (MessageBox.Show("Удалить выбранный шаблон?", "Шаблоны",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            await _manager.DeleteTemplateAsync(template.Id);
            await LoadTemplatesAsync();
            Message = "Шаблон удалён.";
        }
    }

    private async Task LoadTemplatesAsync()
    {
        Templates = await _manager.GetTemplatesAsync();
        OnPropertyChanged(nameof(Templates));
    }

    private void AddEntry()
    {
        var entry = new EditableScheduleEntry();
        Items.Add(entry);
        SelectedEntry = entry;
    }

    private void RemoveEntry()
    {
        if (SelectedEntry is { } entry)
        {
            Items.Remove(entry);
            SelectedEntry = Items.FirstOrDefault();
        }
    }

    private void AddDose()
    {
        SelectedEntry?.Doses.Add(new EditableScheduleEntry.EditableDose());
    }

    private void RemoveDose()
    {
        if (SelectedDose is { } dose)
        {
            SelectedEntry?.Doses.Remove(dose);
        }
    }

    private void Clear()
    {
        if (MessageBox.Show("Очистить редактируемое содержимое?", "Черновик",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            Items.Clear();
            SelectedEntry = null;
        }
    }

    private Task Edit(Action action) => RunAsync(() =>
    {
        action();
        return Task.CompletedTask;
    }, "Не удалось выполнить действие в редакторе.");

    private async Task RunAsync(Func<Task> action, string error)
    {
        if (!IsIdle)
        {
            return;
        }

        IsIdle = false;
        Message = null;
        try
        {
            await action();
        }
        catch (InvalidOperationException failure)
        {
            Message = failure.Message;
        }
        catch (Exception)
        {
            Message = error;
        }
        finally
        {
            IsIdle = true;
        }
    }
}
