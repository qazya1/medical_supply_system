using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Client.Infrastructure;

public sealed class ScheduleTemplateConfiguration : IEntityTypeConfiguration<ScheduleTemplateEntity>
{
    public void Configure(EntityTypeBuilder<ScheduleTemplateEntity> b)
    {
        b.ToTable("ScheduleTemplates");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).IsRequired();
        b.HasMany(x => x.Entries).WithOne()
            .HasForeignKey(x => x.TemplateId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class TemplateEntryConfiguration : IEntityTypeConfiguration<TemplateEntryEntity>
{
    public void Configure(EntityTypeBuilder<TemplateEntryEntity> b)
    {
        b.ToTable("TemplateEntries");
        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.TemplateId, x.Position }).IsUnique();
        b.HasMany(x => x.Doses).WithOne()
            .HasForeignKey(x => x.TemplateEntryId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class TemplateDoseConfiguration : IEntityTypeConfiguration<TemplateDoseEntity>
{
    public void Configure(EntityTypeBuilder<TemplateDoseEntity> b)
    {
        b.ToTable("TemplateDoses", table => table.HasCheckConstraint(
            "CK_TemplateDoses_TabletCount", "TabletCount > 0"));

        b.HasKey(x => new { x.TemplateEntryId, x.Position });
        b.Property(x => x.Name).IsRequired();
    }
}
