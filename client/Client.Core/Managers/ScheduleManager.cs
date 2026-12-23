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

    public Task<Schedule?> GetCurrentScheduleAsync() =>
        throw new NotImplementedException();

    public Task<Schedule?> GetDraftAsync() =>
        throw new NotImplementedException();

    public Task<Schedule> CreateDraft(long? sourceId = null) =>
        throw new NotImplementedException();

    public Task<ValidationResult> ValidateDraftAsync(Schedule draft) =>
        throw new NotImplementedException();

    public Task<long> SaveScheduleAndPlanAsync(Schedule draft) =>
        throw new NotImplementedException();

    public Task UpdateActualStatusAsync(long entryId, ActualIntakeStatus status) =>
        throw new NotImplementedException();

    public Task<Schedule> ApplyTemplateAsync(long templateId, DateTime startDate) =>
        throw new NotImplementedException();

    public Task SaveTemplateAsync(string name, long scheduleId) =>
        throw new NotImplementedException();

    public Task DeleteTemplateAsync(long templateId) =>
        throw new NotImplementedException();
}
