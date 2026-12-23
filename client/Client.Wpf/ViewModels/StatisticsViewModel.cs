using Client.Core;

namespace Client.Wpf;

public sealed class StatisticsViewModel : ViewModelBase
{
    private readonly StatisticsManager _statisticsManager;

    public StatisticsViewModel(StatisticsManager statisticsManager)
    {
        _statisticsManager = statisticsManager;
    }

    public StatisticsFilter Filter { get; set; } = new(null, null, null, null);
    public StatisticsResult? Result { get; private set; }

    public Task RefreshAsync() =>
        throw new NotImplementedException();

    public Task ShowDetailsAsync(long entryId) =>
        throw new NotImplementedException();
}
