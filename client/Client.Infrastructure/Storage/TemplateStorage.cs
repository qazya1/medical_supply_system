using Client.Core;
using Microsoft.EntityFrameworkCore;

namespace Client.Infrastructure;

public sealed class TemplateStorage : ITemplateStorage
{
    private readonly LocalDatabase _database;

    public TemplateStorage(LocalDatabase database)
    {
        _database = database;
    }

    public async Task<ScheduleTemplate?> GetTemplateAsync(long id)
    {
        await using var db = _database.CreateContext();
        var template = await ReadTemplates(db).SingleOrDefaultAsync(item => item.Id == id);
        return template is null ? null : ToModel(template);
    }

    public async Task<IReadOnlyList<ScheduleTemplate>> GetTemplatesAsync()
    {
        await using var db = _database.CreateContext();
        var templates = await ReadTemplates(db).OrderBy(item => item.Name).ThenBy(item => item.Id).ToListAsync();
        return templates.Select(ToModel).ToArray();
    }

    public async Task SaveTemplateAsync(ScheduleTemplate template)
    {
        await using var db = _database.CreateContext();
        var entity = new ScheduleTemplateEntity
        {
            Name = template.Name,
            Entries = template.Entries.Select((entry, position) => new TemplateEntryEntity
            {
                Position = position,
                DayOffset = entry.DayOffset,
                Time = entry.Time,
                Doses = entry.Doses.Select((dose, dosePosition) => new TemplateDoseEntity
                {
                    Position = dosePosition,
                    Name = dose.Name,
                    TabletCount = dose.TabletCount
                }).ToList()
            }).ToList()
        };

        db.Add(entity);
        await db.SaveChangesAsync();
    }

    public async Task DeleteTemplateAsync(long id)
    {
        await using var db = _database.CreateContext();
        await db.Set<ScheduleTemplateEntity>().Where(item => item.Id == id).ExecuteDeleteAsync();
    }

    private static IQueryable<ScheduleTemplateEntity> ReadTemplates(ClientDbContext db) =>
        db.Set<ScheduleTemplateEntity>().AsNoTracking()
            .Include(item => item.Entries).ThenInclude(entry => entry.Doses);

    private static ScheduleTemplate ToModel(ScheduleTemplateEntity template) => new()
    {
        Id = template.Id,
        Name = template.Name,
        Entries = template.Entries.OrderBy(entry => entry.Position)
            .Select(entry => new TemplateEntry(entry.DayOffset, entry.Time, entry.Doses.OrderBy(dose => dose.Position)
                .Select(dose => new MedicationDose(dose.Name, dose.TabletCount)).ToList()))
            .ToList()
    };
}
