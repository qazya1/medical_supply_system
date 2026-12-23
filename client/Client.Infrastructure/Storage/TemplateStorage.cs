using Client.Core;

namespace Client.Infrastructure;

public sealed class TemplateStorage : ITemplateStorage
{
    private readonly LocalDatabase _database;

    public TemplateStorage(LocalDatabase database)
    {
        _database = database;
    }

    public Task<ScheduleTemplate?> GetTemplateAsync(long id) =>
        throw new NotImplementedException();

    public Task<IReadOnlyList<ScheduleTemplate>> GetTemplatesAsync() =>
        throw new NotImplementedException();

    public Task SaveTemplateAsync(ScheduleTemplate template) =>
        throw new NotImplementedException();

    public Task DeleteTemplateAsync(long id) =>
        throw new NotImplementedException();
}
