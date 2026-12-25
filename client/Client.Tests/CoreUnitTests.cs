using Client.Core;
using Xunit;

namespace Client.Tests;

public sealed class CoreUnitTests
{
    /// <summary>
    /// T-13. UC-01. Установка и очистка сессии.
    /// Подписчик должен получить по одному уведомлению на изменение,
    /// причём новое состояние уже доступно в обработчике.
    /// </summary>
    [Fact]
    public void SessionChangesNotifySubscribers()
    {
        var context = new SessionContext();
        var observed = new List<Session?>();
        context.SessionChanged += (_, _) => observed.Add(context.Current);
        var session = new Session("operator", "test-token",
            new DateTimeOffset(2032, 1, 1, 8, 0, 0, TimeSpan.Zero));

        context.Set(session);
        Assert.Same(session, context.Current);
        Assert.Same(session, Assert.Single(observed));

        context.Clear();
        Assert.Null(context.Current);
        Assert.Equal(2, observed.Count);
        Assert.Null(observed[1]);
    }

    /// <summary>
    /// T-14. UC-02. Проверка ограничения вместимости.
    /// Хранилище настроек сообщает о двух ячейках. Три корректные
    /// порции должны дать единственную ошибку вместимости;
    /// после удаления лишней порции ошибок быть не должно.
    /// </summary>
    [Fact]
    public async Task DraftExceedingCapacityIsRejected()
    {
        var storage = new ValidationStorage();
        var manager = new ScheduleManager(storage, storage, storage);
        var first = DateTime.SpecifyKind(DateTime.Today.AddDays(2).AddHours(8),
            DateTimeKind.Unspecified);
        var draft = new Schedule
        {
            Entries = Enumerable.Range(0, 3).Select(index => new ScheduleEntry
            {
                AppointmentTime = first.AddHours(index),
                Doses = [new MedicationDose("Example", 1)]
            }).ToList()
        };

        var result = await manager.ValidateDraftAsync(draft);

        Assert.Contains("доступно ячеек: 2", Assert.Single(result.Errors));
        Assert.Equal(3, draft.Entries.Count);
        draft.Entries.RemoveAt(2);
        Assert.Empty((await manager.ValidateDraftAsync(draft)).Errors);
    }

    // Только GetCellCountAsync нужен для валидации. Любой неожиданный
    // вызов другого порта завершает тест ошибкой.
    private sealed class ValidationStorage : IDeviceStorage, IScheduleStorage, ITemplateStorage
    {
        public Task<int?> GetCellCountAsync() => Task.FromResult<int?>(2);
        public Task SaveSessionAsync(Session session, int? cellCount = null) => throw new NotSupportedException();
        public Task<Session?> GetSessionAsync() => throw new NotSupportedException();
        public Task ClearSessionAsync() => throw new NotSupportedException();
        public Task SaveCellCountAsync(int count) => throw new NotSupportedException();
        public Task<Schedule?> GetCurrentScheduleAsync() => throw new NotSupportedException();
        public Task<Schedule?> GetDraftAsync() => throw new NotSupportedException();
        public Task<Schedule?> GetScheduleAsync(long id) => throw new NotSupportedException();
        public Task<long> SaveDraftAsync(Schedule draft) => throw new NotSupportedException();
        public Task SetInstallationPendingAsync(long id, bool pending) => throw new NotSupportedException();
        public Task ActivateScheduleAsync(long id, DateTime? replacedAt) => throw new NotSupportedException();
        public Task FinishScheduleAsync(long id, DateTime? closedAt) => throw new NotSupportedException();
        public Task UpdateActualStatusAsync(long entryId, ActualIntakeStatus status) => throw new NotSupportedException();
        public Task ConfirmLoadedAsync(long entryId) => throw new NotSupportedException();
        public Task<IReadOnlyList<long>> GetLoadingConfirmationsAsync(long id) => throw new NotSupportedException();
        public Task<IReadOnlyList<ScheduleEntry>> ReadHistoryAsync(StatisticsFilter filter) => throw new NotSupportedException();
        public Task<ScheduleEntry?> GetIntakeEntryAsync(long entryId) => throw new NotSupportedException();
        public Task<ScheduleTemplate?> GetTemplateAsync(long id) => throw new NotSupportedException();
        public Task<IReadOnlyList<ScheduleTemplate>> GetTemplatesAsync() => throw new NotSupportedException();
        public Task SaveTemplateAsync(ScheduleTemplate template) => throw new NotSupportedException();
        public Task DeleteTemplateAsync(long id) => throw new NotSupportedException();
    }
}
