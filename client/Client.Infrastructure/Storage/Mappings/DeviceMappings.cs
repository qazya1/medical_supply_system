using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Client.Infrastructure;

public sealed class DeviceSettingsConfiguration : IEntityTypeConfiguration<DeviceSettingsEntity>
{
    public void Configure(EntityTypeBuilder<DeviceSettingsEntity> b)
    {
        b.ToTable("DeviceSettings", table =>
        {
            table.HasCheckConstraint("CK_DeviceSettings_Id", "Id = 1");
            table.HasCheckConstraint("CK_DeviceSettings_CellCount", "CellCount IS NULL OR CellCount > 0");
        });

        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.HasOne(x => x.Session).WithOne()
            .HasForeignKey<SessionEntity>(x => x.SettingsId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class SessionConfiguration : IEntityTypeConfiguration<SessionEntity>
{
    public void Configure(EntityTypeBuilder<SessionEntity> b)
    {
        b.ToTable("Session", table => table.HasCheckConstraint("CK_Session_SettingsId", "SettingsId = 1"));
        b.HasKey(x => x.SettingsId);
        b.Property(x => x.Login).IsRequired();
        b.Property(x => x.ProtectedToken).IsRequired();
    }
}

public sealed class DeviceEventConfiguration : IEntityTypeConfiguration<DeviceEventEntity>
{
    public void Configure(EntityTypeBuilder<DeviceEventEntity> b)
    {
        b.ToTable("DeviceEvents", table =>
        {
            table.HasCheckConstraint("CK_DeviceEvents_DeviceMode",
                "DeviceMode IN ('IDLE', 'EXECUTION', 'LOADING', 'AWAITING_LOADING')");
            table.HasCheckConstraint("CK_DeviceEvents_EventType",
                "EventType IN ('CELL_UNLOCKED', 'CELL_OPENED', 'CELL_CLOSED', 'CELL_LOCKED', " +
                "'INTAKE_DUE', 'LOADING_REQUIRED', 'DEVICE_ERROR')");
        });

        b.HasKey(x => x.EventId);
        b.Property(x => x.EventId).ValueGeneratedNever();
        b.Property(x => x.EventType).IsRequired();
        b.Property(x => x.DeviceMode).IsRequired();

        // Events can arrive before the corresponding schedule exists locally.
        b.HasIndex(x => new { x.ScheduleId, x.CellId, x.OccurredAt });
    }
}
