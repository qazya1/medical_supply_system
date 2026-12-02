using MedicationSystem.Server.Data;
using MedicationSystem.Server.Domain;
using MedicationSystem.Shared;
using Microsoft.EntityFrameworkCore;

namespace MedicationSystem.Server.Managers;

public sealed class PatientsManager(MedicalDbContext db)
{
    public async Task<IReadOnlyList<PatientInfo>> GetVisibleAsync(int userId, UserRole role, CancellationToken cancellationToken = default)
    {
        var query = db.Patients.AsQueryable();
        query = role switch
        {
            UserRole.Doctor => query.Where(x => x.DoctorId == userId),
            UserRole.Nurse => query.Where(x => x.NurseId == userId),
            _ => query.Where(x => x.Id == userId)
        };
        return await query.Select(x => new PatientInfo(x.Id, x.Phone, x.FirstName, x.LastName, x.Patronymic,
            x.DoctorId, x.NurseId, x.Devices.Select(d => d.Id).ToArray())).ToListAsync(cancellationToken);
    }

    public Task<PatientInfo?> GetInfoAsync(int patientId, CancellationToken cancellationToken = default) =>
        db.Patients.Where(x => x.Id == patientId).Select(x => new PatientInfo(x.Id, x.Phone, x.FirstName,
            x.LastName, x.Patronymic, x.DoctorId, x.NurseId, x.Devices.Select(d => d.Id).ToArray()))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<ManagerResult<PatientInfo>> RegisterAsync(int doctorId, PatientCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        var phone = UserCredentials.NormalizePhone(request.Phone);
        if (string.IsNullOrWhiteSpace(phone) || string.IsNullOrWhiteSpace(request.Password) ||
            string.IsNullOrWhiteSpace(request.FirstName) || string.IsNullOrWhiteSpace(request.LastName))
            return new(ResultCode.IncorrectData);

        var firstName = request.FirstName.Trim();
        var lastName = request.LastName.Trim();
        var patronymic = request.Patronymic?.Trim();
        var nameKey = UserCredentials.NormalizeName(lastName, firstName, patronymic);
        if (await db.Users.AnyAsync(u => u.Phone == phone || u.FullNameNormalized == nameKey, cancellationToken))
            return new(ResultCode.Conflict, Message: "Телефон или ФИО уже используются");

        var patient = UserCredentials.Create<Patient>(phone, firstName, lastName, patronymic, request.Password);
        patient.DoctorId = doctorId;
        db.Patients.Add(patient);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return new(ResultCode.Conflict, Message: "Телефон или ФИО уже используются");
        }

        return new(ResultCode.Success, new PatientInfo(patient.Id, phone, patient.FirstName, patient.LastName,
            patient.Patronymic, doctorId, null, []));
    }
}
