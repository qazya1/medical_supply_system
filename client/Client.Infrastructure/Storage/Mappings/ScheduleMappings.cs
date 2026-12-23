using Client.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Client.Infrastructure;

public sealed class ScheduleConfiguration : IEntityTypeConfiguration<Schedule>
{
    public void Configure(EntityTypeBuilder<Schedule> b)
    {
        b.ToTable("Schedules", table => table.HasCheckConstraint(
            "CK_Schedules_Status", "Status IN ('Draft', 'Active', 'Finished', 'Replaced')"));

        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedOnAdd();
        b.Property(x => x.Status).HasConversion<string>().IsRequired();
        b.Property<DateTime?>("ClosedAt");
        b.Property(x => x.InstallationPending).HasDefaultValue(false);

        b.HasIndex(x => x.Status, "UX_Schedules_Active").IsUnique().HasFilter("Status = 'Active'");
        b.HasIndex(x => x.Status, "UX_Schedules_Draft").IsUnique().HasFilter("Status = 'Draft'");

        b.HasMany(x => x.Entries).WithOne()
            .HasForeignKey(x => x.ScheduleId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ScheduleEntryConfiguration : IEntityTypeConfiguration<ScheduleEntry>
{
    public void Configure(EntityTypeBuilder<ScheduleEntry> b)
    {
        b.ToTable("ScheduleEntries", table => table.HasCheckConstraint(
            "CK_ScheduleEntries_ActualStatus", "ActualStatus IN ('Unknown', 'Taken', 'NotTaken', 'Cancelled')"));

        b.HasKey(x => x.Id);
        b.Property<int>("Position");
        b.Property<bool>("LoadingConfirmed");
        b.Property(x => x.ActualStatus).HasConversion<string>().IsRequired();

        b.HasIndex("ScheduleId", "Position").IsUnique();
        b.HasIndex(x => new { x.ScheduleId, x.CellId }).IsUnique().HasFilter("CellId IS NOT NULL");

        b.OwnsMany(x => x.Doses, doses =>
        {
            doses.ToTable("ScheduleDoses", table => table.HasCheckConstraint(
                "CK_ScheduleDoses_TabletCount", "TabletCount > 0"));

            doses.WithOwner().HasForeignKey("EntryId");
            doses.Property<int>("Position").ValueGeneratedNever();
            doses.HasKey("EntryId", "Position");
            doses.Property(x => x.Name).IsRequired();
        });
    }
}
