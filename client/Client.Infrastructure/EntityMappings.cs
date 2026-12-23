using Client.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace Client.Infrastructure;
public sealed class ScheduleConfiguration : IEntityTypeConfiguration<Schedule>
{ public void Configure(EntityTypeBuilder<Schedule> b) { b.ToTable("Schedules"); b.HasKey(x=>x.Id); b.Property(x=>x.Status).HasConversion<string>().IsRequired(); b.Property<DateTime?>("ClosedAt"); b.HasMany(x=>x.Entries).WithOne().HasForeignKey(x=>x.ScheduleId).OnDelete(DeleteBehavior.Cascade); } }
public sealed class ScheduleEntryConfiguration : IEntityTypeConfiguration<ScheduleEntry>
{ public void Configure(EntityTypeBuilder<ScheduleEntry> b) { b.ToTable("ScheduleEntries"); b.HasKey(x=>x.Id); b.Property<int>("Position").IsRequired(); b.Property(x=>x.AppointmentTime).IsRequired(); b.Property(x=>x.ActualStatus).HasConversion<string>().IsRequired(); b.Property<bool>("LoadingConfirmed").IsRequired(); b.HasIndex(x=>new{x.ScheduleId,Position=b.Property<int>("Position")}).IsUnique(); b.HasIndex(x=>new{x.ScheduleId,x.CellId}).IsUnique().HasFilter("CellId IS NOT NULL"); } }
public sealed class ScheduleDoseEntity { public long EntryId {get;set;} public int Position {get;set;} public string Name {get;set;}=""; public int TabletCount {get;set;} }
public sealed class ScheduleDoseConfiguration : IEntityTypeConfiguration<ScheduleDoseEntity>
{ public void Configure(EntityTypeBuilder<ScheduleDoseEntity> b) { b.ToTable("ScheduleDoses",t=>t.HasCheckConstraint("CK_ScheduleDoses_TabletCount","TabletCount > 0")); b.HasKey(x=>new{x.EntryId,x.Position}); b.Property(x=>x.Name).IsRequired(); } }
public sealed class DeviceEventEntity { public long EventId {get;set;} public string EventType {get;set;}=""; public DateTime OccurredAt {get;set;} public long? ScheduleId {get;set;} public string DeviceMode {get;set;}=""; public int? CellId {get;set;} public string? ErrorCode {get;set;} }
public sealed class DeviceEventConfiguration : IEntityTypeConfiguration<DeviceEventEntity>
{ public void Configure(EntityTypeBuilder<DeviceEventEntity> b) { b.ToTable("DeviceEvents"); b.HasKey(x=>x.EventId); b.HasIndex(x=>x.EventId).IsUnique(); b.Property(x=>x.EventType).IsRequired(); b.Property(x=>x.OccurredAt).IsRequired(); b.Property(x=>x.DeviceMode).IsRequired(); } }
