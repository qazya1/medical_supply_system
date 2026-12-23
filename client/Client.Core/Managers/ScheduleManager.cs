namespace Client.Core;

public sealed class ScheduleManager
{
    private readonly IScheduleStorage _scheduleStorage;
    private readonly ITemplateStorage _templateStorage;
    private readonly IDeviceStorage _deviceStorage;

    public ScheduleManager(
        IScheduleStorage scheduleStorage,
        ITemplateStorage templateStorage,
        IDeviceStorage deviceStorage)
    {
        _scheduleStorage = scheduleStorage;
        _templateStorage = templateStorage;
        _deviceStorage = deviceStorage;
    }

    public Task<Schedule?> GetCurrentScheduleAsync() => _scheduleStorage.GetCurrentScheduleAsync();

    public Task<Schedule?> GetDraftAsync() => _scheduleStorage.GetDraftAsync();

    public Task<int?> GetCellCountAsync() => _deviceStorage.GetCellCountAsync();

    public Task<IReadOnlyList<ScheduleTemplate>> GetTemplatesAsync() => _templateStorage.GetTemplatesAsync();

    public async Task<Schedule> CreateDraft(long? sourceId = null)
    {
        var draft = new Schedule { Status = ScheduleLifecycle.Draft };
        if (sourceId is null)
        {
            return draft;
        }

        var source = await _scheduleStorage.GetScheduleAsync(sourceId.Value)
            ?? throw new InvalidOperationException("Исходное расписание больше не доступно.");
        draft.Entries = source.Entries.Select(entry => new ScheduleEntry
        {
            AppointmentTime = entry.AppointmentTime,
            Doses = CopyDoses(entry.Doses)
        }).ToList();
        return draft;
    }

    public async Task<ValidationResult> ValidateDraftAsync(Schedule draft)
    {
        var errors = new List<string>();
        var cellCount = await GetCellCountAsync();
        if (cellCount is null or <= 0)
        {
            errors.Add("Количество ячеек неизвестно. Войдите в устройство, чтобы получить его.");
        }
        else if (draft.Entries.Count > cellCount)
        {
            errors.Add($"В расписании {draft.Entries.Count} порций, доступно ячеек: {cellCount}.");
        }

        if (draft.Status != ScheduleLifecycle.Draft)
        {
            errors.Add("Сохранять можно только черновик.");
        }

        if (draft.Entries.Count == 0)
        {
            errors.Add("Добавьте хотя бы одну порцию.");
            return new ValidationResult(errors);
        }

        var earliest = DateTime.SpecifyKind(DateTime.Now.AddMinutes(5), DateTimeKind.Unspecified);
        if (draft.Entries[0].AppointmentTime < earliest)
        {
            errors.Add("Первая порция должна быть назначена минимум через пять минут.");
        }

        for (var index = 0; index < draft.Entries.Count; index++)
        {
            var entry = draft.Entries[index];
            var label = $"Порция {index + 1}";
            if (entry.AppointmentTime.Kind != DateTimeKind.Unspecified)
            {
                errors.Add($"{label}: укажите местные дату и время без часового смещения.");
            }

            if (index > 0 && entry.AppointmentTime < draft.Entries[index - 1].AppointmentTime)
            {
                errors.Add($"{label}: время не может быть раньше предыдущей порции.");
            }

            if (!HasValidDoses(entry.Doses))
            {
                errors.Add($"{label}: добавьте препараты с названиями и положительным целым количеством таблеток.");
            }
        }

        return new ValidationResult(errors);
    }

    public async Task<long> SaveScheduleAndPlanAsync(Schedule draft)
    {
        await EnsureValidDraftAsync(draft);
        var plan = new Schedule
        {
            Id = draft.Id,
            Status = ScheduleLifecycle.Draft,
            Entries = draft.Entries.Select((entry, index) => new ScheduleEntry
            {
                AppointmentTime = entry.AppointmentTime,
                CellId = index + 1,
                ActualStatus = ActualIntakeStatus.Unknown,
                Doses = entry.Doses.Select(dose => dose with { Name = dose.Name.Trim() }).ToList()
            }).ToList()
        };

        return await _scheduleStorage.SaveDraftAsync(plan);
    }

    public async Task UpdateActualStatusAsync(long entryId, ActualIntakeStatus status, long? scheduleId=null)
    {
        if (status is not (ActualIntakeStatus.Unknown or ActualIntakeStatus.Taken or ActualIntakeStatus.NotTaken))
        {
            throw new InvalidOperationException("Этот статус нельзя указать вручную.");
        }

        if (scheduleId is long id)
        {
            bool was_loaded = (await _scheduleStorage.GetLoadingConfirmationsAsync(id)).Count() > 0;

            if (!was_loaded)
            {
                throw new InvalidOperationException("Загрузка лекарств ещё не проводилась, расписание не использовалось.");
            }
        }

        await _scheduleStorage.UpdateActualStatusAsync(entryId, status);
    }

    public async Task<Schedule> ApplyTemplateAsync(long templateId, DateTime startDate)
    {
        if (startDate.Kind != DateTimeKind.Unspecified)
        {
            throw new InvalidOperationException("Выберите местную дату начала без часового смещения.");
        }

        var template = await _templateStorage.GetTemplateAsync(templateId)
            ?? throw new InvalidOperationException("Шаблон больше не доступен.");
        var start = DateOnly.FromDateTime(startDate);
        var maxOffset = DateOnly.MaxValue.DayNumber - start.DayNumber;
        if (template.Entries.Any(entry => entry.DayOffset < 0 || entry.DayOffset > maxOffset))
        {
            throw new InvalidOperationException("Пункты шаблона выходят за допустимые границы календаря.");
        }

        var draft = new Schedule
        {
            Status = ScheduleLifecycle.Draft,
            Entries = template.Entries.Select(entry => new ScheduleEntry
            {
                AppointmentTime = start.AddDays(entry.DayOffset).ToDateTime(entry.Time),
                Doses = CopyDoses(entry.Doses)
            }).ToList()
        };

        await EnsureValidDraftAsync(draft);
        return draft;
    }

    public async Task SaveTemplateAsync(string name, long scheduleId)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("Введите название шаблона.");
        }

        var source = await _scheduleStorage.GetScheduleAsync(scheduleId)
            ?? throw new InvalidOperationException("Исходное расписание больше не доступно.");
        if (source.Entries.Count == 0 || source.Entries.Any(entry => !HasValidDoses(entry.Doses)))
        {
            throw new InvalidOperationException("В исходном расписании нет корректно заполненных порций.");
        }

        var firstDay = DateOnly.FromDateTime(source.Entries[0].AppointmentTime).DayNumber;
        var template = new ScheduleTemplate
        {
            Name = name.Trim(),
            Entries = source.Entries.Select(entry => new TemplateEntry(
                DateOnly.FromDateTime(entry.AppointmentTime).DayNumber - firstDay,
                TimeOnly.FromDateTime(entry.AppointmentTime),
                CopyDoses(entry.Doses))).ToList()
        };
        await _templateStorage.SaveTemplateAsync(template);
    }

    public Task DeleteTemplateAsync(long templateId) => _templateStorage.DeleteTemplateAsync(templateId);

    private async Task EnsureValidDraftAsync(Schedule draft)
    {
        var validation = await ValidateDraftAsync(draft);
        if (validation.Errors.Count != 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, validation.Errors));
        }
    }

    private static bool HasValidDoses(List<MedicationDose> doses) =>
        doses.Count != 0 && doses.All(dose => !string.IsNullOrWhiteSpace(dose.Name) && dose.TabletCount > 0);

    private static List<MedicationDose> CopyDoses(List<MedicationDose> doses) =>
        doses.Select(dose => new MedicationDose(dose.Name, dose.TabletCount)).ToList();
}
