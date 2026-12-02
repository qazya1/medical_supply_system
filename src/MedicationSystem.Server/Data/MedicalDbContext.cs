using MedicationSystem.Server.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using System.Globalization;

namespace MedicationSystem.Server.Data;

public sealed class MedicalDbContext(DbContextOptions<MedicalDbContext> options) : DbContext(options)
{
    private static readonly ValueConverter<DateTimeOffset, long> UtcTicksConverter = new(v => v.UtcTicks, v => new DateTimeOffset(v, TimeSpan.Zero));
    private static readonly ValueConverter<DateTimeOffset?, long?> NullableUtcTicksConverter = new(v => v.HasValue ? v.Value.UtcTicks : null, v => v.HasValue ? new DateTimeOffset(v.Value, TimeSpan.Zero) : null);
    private static readonly ValueConverter<decimal, string> DecimalTextConverter = new(v => v.ToString(CultureInfo.InvariantCulture), v => decimal.Parse(v, CultureInfo.InvariantCulture));
    public DbSet<User> Users => Set<User>();
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<Cell> Cells => Set<Cell>();
    public DbSet<Drug> Drugs => Set<Drug>();
    public DbSet<Schedule> Schedules => Set<Schedule>();
    public DbSet<ScheduleUnit> ScheduleUnits => Set<ScheduleUnit>();
    public DbSet<DailyTask> DailyTasks => Set<DailyTask>();
    public DbSet<ScheduleTask> ScheduleTasks => Set<ScheduleTask>();
    public DbSet<ScheduleLoadingTask> LoadingTasks => Set<ScheduleLoadingTask>();
    public DbSet<LoadingTaskCell> LoadingTaskCells => Set<LoadingTaskCell>();
    public DbSet<ScheduleArchiveUnit> ScheduleArchive => Set<ScheduleArchiveUnit>();
    public DbSet<DailyRun> DailyRuns => Set<DailyRun>();
    public DbSet<UserNotification> Notifications => Set<UserNotification>();
    public DbSet<DirectAccessLog> DirectAccessLogs => Set<DirectAccessLog>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<User>().ToTable("Users").HasDiscriminator<string>("UserType").HasValue<Doctor>("Doctor").HasValue<Nurse>("Nurse").HasValue<Patient>("Patient");
        model.Entity<User>().HasIndex(x => x.Phone).IsUnique();
        model.Entity<User>().HasIndex(x => x.FullNameNormalized).IsUnique();
        model.Entity<Patient>().HasOne(x => x.Doctor).WithMany(x => x.Patients).HasForeignKey(x => x.DoctorId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Patient>().HasOne(x => x.Nurse).WithMany(x => x.Patients).HasForeignKey(x => x.NurseId).OnDelete(DeleteBehavior.SetNull);
        model.Entity<Device>().HasMany(x => x.Cells).WithOne(x => x.Device).HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<Cell>().HasAlternateKey(x => new { x.DeviceId, x.Id });
        model.Entity<Schedule>().HasIndex(x => x.PatientId).IsUnique();
        model.Entity<Schedule>().HasMany(x => x.Units).WithOne(x => x.Schedule).HasForeignKey(x => x.ScheduleId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<ScheduleUnit>().Property(x => x.Dose).HasConversion(DecimalTextConverter);
        model.Entity<ScheduleUnit>().HasOne(x => x.Drug).WithMany().HasForeignKey(x => x.DrugId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<ScheduleUnit>().HasOne<Cell>().WithMany().HasForeignKey(x => new { x.DeviceId, x.CellId }).HasPrincipalKey(x => new { x.DeviceId, Id = x.Id }).OnDelete(DeleteBehavior.Restrict);
        model.Entity<DailyTask>().ToTable("DailyTasks").HasDiscriminator<string>("TaskType").HasValue<ScheduleTask>("Intake").HasValue<ScheduleLoadingTask>("Loading");
        model.Entity<DailyTask>().HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<DailyTask>().HasIndex(x => new { x.PatientId, x.Date });
        model.Entity<DailyTask>().Property(x => x.PlannedTime).HasConversion(UtcTicksConverter);
        model.Entity<ScheduleTask>().Property(x => x.ActualTime).HasConversion(NullableUtcTicksConverter);
        model.Entity<ScheduleLoadingTask>().Property(x => x.CompletedAt).HasConversion(NullableUtcTicksConverter);
        model.Entity<ScheduleLoadingTask>().HasMany(x => x.RequiredCells).WithOne(x => x.LoadingTask).HasForeignKey(x => x.LoadingTaskId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<ScheduleLoadingTask>().HasIndex(x => new { x.PatientId, x.Date }).IsUnique().HasFilter("\"TaskType\" = 'Loading'");
        model.Entity<LoadingTaskCell>().HasKey(x => new { x.LoadingTaskId, x.DeviceId, x.CellId });
        model.Entity<LoadingTaskCell>().HasOne<Cell>().WithMany().HasForeignKey(x => new { x.DeviceId, x.CellId }).HasPrincipalKey(x => new { x.DeviceId, Id = x.Id }).OnDelete(DeleteBehavior.Restrict);
        model.Entity<ScheduleArchiveUnit>().ToTable("ScheduleArchiveUnits");
        model.Entity<ScheduleArchiveUnit>().HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<ScheduleArchiveUnit>().HasOne<Drug>().WithMany().HasForeignKey(x => x.DrugId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<DailyRun>().HasKey(x => x.Date);
        model.Entity<UserNotification>().HasKey(x => x.EventId);
        model.Entity<UserNotification>().HasIndex(x => new { x.RecipientUserId, x.AcknowledgedAt });
        model.Entity<UserNotification>().Property(x => x.CreatedAt).HasConversion(UtcTicksConverter);
        model.Entity<UserNotification>().Property(x => x.AcknowledgedAt).HasConversion(NullableUtcTicksConverter);
        model.Entity<DirectAccessLog>().HasIndex(x => x.OperationId).IsUnique();
        model.Entity<DirectAccessLog>().HasOne<Doctor>().WithMany().HasForeignKey(x => x.DoctorId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<DirectAccessLog>().HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<DirectAccessLog>().Property(x => x.UnlockedAt).HasConversion(UtcTicksConverter);
        model.Entity<DirectAccessLog>().Property(x => x.OpenedAt).HasConversion(NullableUtcTicksConverter);
        model.Entity<DirectAccessLog>().Property(x => x.ClosedAt).HasConversion(NullableUtcTicksConverter);
        model.Entity<DirectAccessLog>().Property(x => x.LockedAt).HasConversion(NullableUtcTicksConverter);
        model.Entity<ScheduleArchiveUnit>().Property(x => x.ActualTime).HasConversion(NullableUtcTicksConverter);
    }
}
