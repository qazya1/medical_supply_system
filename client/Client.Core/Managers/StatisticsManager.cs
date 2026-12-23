namespace Client.Core;

public sealed class StatisticsManager
{
    private readonly IScheduleStorage _scheduleStorage;
    private readonly IEventStorage _eventStorage;

    public StatisticsManager(IScheduleStorage scheduleStorage, IEventStorage eventStorage)
    {
        _scheduleStorage = scheduleStorage;
        _eventStorage = eventStorage;
    }

    public Task<StatisticsResult> GetStatisticsAsync(StatisticsFilter filter) =>
        throw new NotImplementedException();

    public Task<IntakeDetails> GetIntakeDetailsAsync(long entryId) =>
        throw new NotImplementedException();
}
