namespace Client.Core;

public interface ITemplateStorage
{
    Task<ScheduleTemplate?> GetTemplateAsync(long id);
    Task<IReadOnlyList<ScheduleTemplate>> GetTemplatesAsync();
    Task SaveTemplateAsync(ScheduleTemplate template);
    Task DeleteTemplateAsync(long id);
}
