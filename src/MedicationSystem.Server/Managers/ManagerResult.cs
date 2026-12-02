using MedicationSystem.Shared;

namespace MedicationSystem.Server.Managers;

public sealed record ManagerResult<T>(ResultCode Code, T? Data = default, string? Message = null, string? ErrorCode = null)
{
    public bool Succeeded => Code == ResultCode.Success;
}
