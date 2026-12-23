using System.Collections.ObjectModel;
using System.Globalization;
using Client.Core;

namespace Client.Wpf;

public sealed class EditableScheduleEntry : ViewModelBase
{
    private DateTime? _date;
    private string _time = "";

    public EditableScheduleEntry(ScheduleEntry? entry = null)
    {
        if (entry is not null)
        {
            _date = entry.AppointmentTime.Date;
            _time = entry.AppointmentTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            foreach (var dose in entry.Doses)
            {
                Doses.Add(new EditableDose { Name = dose.Name, Quantity = dose.TabletCount.ToString(CultureInfo.InvariantCulture) });
            }
        }
    }

    public DateTime? Date
    {
        get => _date;
        set
        {
            _date = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Caption));
        }
    }

    public string Time
    {
        get => _time;
        set
        {
            _time = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Caption));
        }
    }

    public string Caption => $"{Date?.ToString("dd.MM.yyyy") ?? "Без даты"}  {Time}";

    public ObservableCollection<EditableDose> Doses { get; } = [];

    public sealed class EditableDose
    {
        public string Name { get; set; } = "";
        public string Quantity { get; set; } = "1";
    }
}
