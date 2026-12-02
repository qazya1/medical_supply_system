using MedicationSystem.Server.Data;
using MedicationSystem.Server.Devices;
using MedicationSystem.Server.Domain;
using MedicationSystem.Shared;
using Microsoft.EntityFrameworkCore;

namespace MedicationSystem.Server.Managers;

public sealed class UsersRepository(MedicalDbContext db)
{
    public Task<User?> FindByPhoneAsync(string normalizedPhone, CancellationToken ct = default) =>
        db.Users.SingleOrDefaultAsync(u => u.Phone == normalizedPhone, ct);

    public Task<User?> FindByIdAsync(int userId, CancellationToken ct = default) =>
        db.Users.SingleOrDefaultAsync(u => u.Id == userId, ct);

    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public sealed class NursesManager(MedicalDbContext db)
{
    public async Task<IReadOnlyList<NurseInfo>> GetAllAsync(CancellationToken ct = default) =>
        await db.Users.OfType<Nurse>().OrderBy(n => n.LastName).ThenBy(n => n.FirstName)
            .Select(n => new NurseInfo(n.Id, n.FirstName + " " + n.LastName)).ToListAsync(ct);

    public async Task<ManagerResult<bool>> AssignAsync(int patientId, int nurseId, CancellationToken ct = default)
    {
        var patient = await db.Patients.SingleOrDefaultAsync(x => x.Id == patientId, ct);
        if (patient is null) return new(ResultCode.NotFound);
        if (nurseId > 0 && !await db.Users.OfType<Nurse>().AnyAsync(x => x.Id == nurseId, ct)) return new(ResultCode.NotFound);
        patient.NurseId = nurseId > 0 ? nurseId : null;
        await db.SaveChangesAsync(ct);
        return new(ResultCode.Success, true);
    }
}

public sealed class DrugsManager(MedicalDbContext db)
{
    public Task<List<DrugInfo>> GetAllAsync(CancellationToken ct = default) =>
        db.Drugs.OrderBy(d => d.Name).Select(d => new DrugInfo(d.Id, d.Name)).ToListAsync(ct);
}

public sealed class DevicesManager(MedicalDbContext db, OperationCoordinator operations)
{
    public async Task<List<DeviceInfo>> GetStatesAsync(int patientId, CancellationToken ct = default)
    {
        var devices = await db.Devices.Where(d => d.PatientId == patientId).Include(d => d.Cells).ToListAsync(ct);
        return devices.Select(d => new DeviceInfo(d.Id, d.Cells.Select(c => new CellInfo(c.Id, c.State, c.IsStateUnconfirmed)).ToArray())).ToList();
    }

    public Task<List<int>> GetAssignableAsync(int patientId, CancellationToken ct = default) =>
        db.Devices.Where(d => d.PatientId == null || d.PatientId == patientId).Select(d => d.Id).ToListAsync(ct);

    public async Task<ManagerResult<bool>> ReplaceAsync(int patientId, int[] deviceIds, CancellationToken ct = default)
    {
        if (operations.IsTransitioning) return new(ResultCode.DayTransitionPending);
        if (deviceIds.Length == 0 || deviceIds.Distinct().Count() != deviceIds.Length) return new(ResultCode.IncorrectData);
        var devices = await db.Devices.Where(d => deviceIds.Contains(d.Id) || d.PatientId == patientId).ToListAsync(ct);
        if (devices.Count(d => deviceIds.Contains(d.Id)) != deviceIds.Length || devices.Any(d => deviceIds.Contains(d.Id) && d.PatientId is not null && d.PatientId != patientId))
            return new(ResultCode.Conflict, ErrorCode: "DEVICE_BUSY");
        var currentBusy = await db.Cells.AnyAsync(c => c.Device!.PatientId == patientId && (c.State != CellState.Blocked || c.Mode != AccessMode.None || c.IsStateUnconfirmed), ct);
        var selectedBusy = await db.Cells.AnyAsync(c => deviceIds.Contains(c.DeviceId) && (c.State != CellState.Blocked || c.Mode != AccessMode.None || c.IsStateUnconfirmed), ct);
        if (currentBusy || selectedBusy) return new(ResultCode.Conflict, ErrorCode: "DEVICE_BUSY");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var device in devices) device.PatientId = deviceIds.Contains(device.Id) ? patientId : null;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(ResultCode.Success, true);
    }
}

public sealed class ScheduleManager(MedicalDbContext db, OperationCoordinator operations)
{
    public async Task<ScheduleData?> GetAsync(int patientId, CancellationToken ct = default)
    {
        var s = await db.Schedules.Include(x => x.Units).SingleOrDefaultAsync(x => x.PatientId == patientId, ct);
        return s is null ? null : new ScheduleData(s.LoadingTime, s.Units.Select(u => new ScheduleUnitData(u.DrugId, u.Dose, u.DeviceId, u.CellId, u.PlannedTime)).ToList());
    }

    public async Task<ManagerResult<bool>> SaveAsync(int patientId, ScheduleData data, CancellationToken ct = default)
    {
        if (operations.IsTransitioning) return new(ResultCode.DayTransitionPending);
        if (data.Units.Count == 0 || data.LoadingTime >= data.Units.Min(u => u.PlannedTime) || data.Units.Any(u => u.Dose <= 0))
            return new(ResultCode.IncorrectData, Message: "Время загрузки должно быть раньше первого приёма; доза положительная");
        var patientDeviceIds = await db.Devices.Where(d => d.PatientId == patientId).Select(d => d.Id).ToListAsync(ct);
        var cellIds = data.Units.Select(u => u.CellId).Distinct().ToArray();
        var cells = await db.Cells.Where(c => cellIds.Contains(c.Id)).Select(c => new { c.Id, c.DeviceId }).ToListAsync(ct);
        var drugIds = data.Units.Select(u => u.DrugId).Distinct().ToArray();
        var drugCount = await db.Drugs.CountAsync(d => drugIds.Contains(d.Id), ct);
        if (data.Units.Any(u => !patientDeviceIds.Contains(u.DeviceId) || !cells.Any(c => c.Id == u.CellId && c.DeviceId == u.DeviceId)) || drugCount != drugIds.Length)
            return new(ResultCode.IncorrectData, Message: "Лекарство, устройство или ячейка не найдены");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var schedule = await db.Schedules.Include(s => s.Units).SingleOrDefaultAsync(s => s.PatientId == patientId, ct);
        if (schedule is null) { schedule = new Schedule { PatientId = patientId }; db.Schedules.Add(schedule); }
        schedule.LoadingTime = data.LoadingTime;
        schedule.Units.Clear();
        foreach (var u in data.Units) schedule.Units.Add(new ScheduleUnit { DrugId = u.DrugId, Dose = u.Dose, DeviceId = u.DeviceId, CellId = u.CellId, PlannedTime = u.PlannedTime });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(ResultCode.Success, true);
    }

    public async Task<ManagerResult<bool>> DeleteAsync(int patientId, CancellationToken ct = default)
    {
        if (operations.IsTransitioning) return new(ResultCode.DayTransitionPending);
        var schedule = await db.Schedules.SingleOrDefaultAsync(s => s.PatientId == patientId, ct);
        if (schedule is not null) db.Schedules.Remove(schedule);
        await db.SaveChangesAsync(ct);
        return new(ResultCode.Success, true);
    }
}
