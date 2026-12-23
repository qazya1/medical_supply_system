using Microsoft.EntityFrameworkCore;

namespace Client.Infrastructure;

public sealed class ClientDbContext : DbContext
{
    public ClientDbContext(DbContextOptions<ClientDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.ApplyConfiguration(new DeviceSettingsConfiguration());
        builder.ApplyConfiguration(new SessionConfiguration());
        builder.ApplyConfiguration(new ScheduleConfiguration());
        builder.ApplyConfiguration(new ScheduleEntryConfiguration());
        builder.ApplyConfiguration(new ScheduleTemplateConfiguration());
        builder.ApplyConfiguration(new TemplateEntryConfiguration());
        builder.ApplyConfiguration(new TemplateDoseConfiguration());
        builder.ApplyConfiguration(new DeviceEventConfiguration());
    }
}
