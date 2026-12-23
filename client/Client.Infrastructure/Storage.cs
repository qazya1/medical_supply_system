using Client.Core;
namespace Client.Infrastructure;
public sealed class DeviceStorage(LocalDatabase database) : IDeviceStorage
{
    public Task SaveSessionAsync(Session session) => throw new NotImplementedException();
    public Task<Session?> GetSessionAsync() => throw new NotImplementedException();
    public Task ClearSessionAsync() => throw new NotImplementedException();
    public Task<int?> GetCellCountAsync() => throw new NotImplementedException();
    public Task SaveCellCountAsync(int count) => throw new NotImplementedException();
}
public sealed class ScheduleStorage(LocalDatabase database) : IScheduleStorage
{
    public Task<Schedule?> GetCurrentScheduleAsync()=>throw new NotImplementedException(); public Task<Schedule?> GetDraftAsync()=>throw new NotImplementedException(); public Task<Schedule?> GetScheduleAsync(long id)=>throw new NotImplementedException(); public Task<long> SaveDraftAsync(Schedule draft)=>throw new NotImplementedException(); public Task ActivateScheduleAsync(long id,DateTime replacedAt)=>throw new NotImplementedException(); public Task FinishScheduleAsync(long id)=>throw new NotImplementedException(); public Task UpdateActualStatusAsync(long entryId,ActualIntakeStatus status)=>throw new NotImplementedException(); public Task ConfirmLoadedAsync(long entryId)=>throw new NotImplementedException(); public Task<IReadOnlyList<long>> GetLoadingConfirmationsAsync(long id)=>throw new NotImplementedException(); public Task<IReadOnlyList<ScheduleEntry>> ReadHistoryAsync(StatisticsFilter filter)=>throw new NotImplementedException(); public Task<ScheduleEntry?> GetIntakeEntryAsync(long entryId)=>throw new NotImplementedException();
}
public sealed class TemplateStorage(LocalDatabase database) : ITemplateStorage { public Task<ScheduleTemplate?> GetTemplateAsync(long id)=>throw new NotImplementedException(); public Task<IReadOnlyList<ScheduleTemplate>> GetTemplatesAsync()=>throw new NotImplementedException(); public Task SaveTemplateAsync(ScheduleTemplate template)=>throw new NotImplementedException(); public Task DeleteTemplateAsync(long id)=>throw new NotImplementedException(); }
public sealed class EventStorage(LocalDatabase database) : IEventStorage { public Task<IReadOnlyList<DeviceEvent>> SaveEventsAsync(IReadOnlyList<DeviceEvent> events)=>throw new NotImplementedException(); public Task<IReadOnlyList<DeviceEvent>> ReadEventsAsync(long? scheduleId,int? cellId)=>throw new NotImplementedException(); }
