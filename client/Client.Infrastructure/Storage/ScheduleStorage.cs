using Client.Core;

namespace Client.Infrastructure;

public sealed class ScheduleStorage : IScheduleStorage
{
    private readonly LocalDatabase _database;

    public ScheduleStorage(LocalDatabase database)
    {
        _database = database;
    }

    public Task<Schedule?> GetCurrentScheduleAsync() =>
        throw new NotImplementedException();

    public Task<Schedule?> GetDraftAsync() =>
        throw new NotImplementedException();

    public Task<Schedule?> GetScheduleAsync(long id) =>
        throw new NotImplementedException();

    public Task<long> SaveDraftAsync(Schedule draft) =>
        throw new NotImplementedException();

    public Task ActivateScheduleAsync(long id, DateTime replacedAt) =>
        throw new NotImplementedException();

    public Task FinishScheduleAsync(long id) =>
        throw new NotImplementedException();

    public Task UpdateActualStatusAsync(long entryId, ActualIntakeStatus status) =>
        throw new NotImplementedException();

    public Task ConfirmLoadedAsync(long entryId) =>
        throw new NotImplementedException();

    public Task<IReadOnlyList<long>> GetLoadingConfirmationsAsync(long id) =>
        throw new NotImplementedException();

    public Task<IReadOnlyList<ScheduleEntry>> ReadHistoryAsync(StatisticsFilter filter) =>
        throw new NotImplementedException();

    public Task<ScheduleEntry?> GetIntakeEntryAsync(long entryId) =>
        throw new NotImplementedException();
}
