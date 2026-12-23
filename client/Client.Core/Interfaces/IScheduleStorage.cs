namespace Client.Core;

public interface IScheduleStorage
{
    Task<Schedule?> GetCurrentScheduleAsync();
    Task<Schedule?> GetDraftAsync();
    Task<Schedule?> GetScheduleAsync(long id);
    Task<long> SaveDraftAsync(Schedule draft);
    Task SetInstallationPendingAsync(long id, bool pending);
    Task ActivateScheduleAsync(long id, DateTime? replacedAt);
    Task FinishScheduleAsync(long id, DateTime? closedAt);
    Task UpdateActualStatusAsync(long entryId, ActualIntakeStatus status);
    Task ConfirmLoadedAsync(long entryId);
    Task<IReadOnlyList<long>> GetLoadingConfirmationsAsync(long id);
    Task<IReadOnlyList<ScheduleEntry>> ReadHistoryAsync(StatisticsFilter filter);
    Task<ScheduleEntry?> GetIntakeEntryAsync(long entryId);
}
