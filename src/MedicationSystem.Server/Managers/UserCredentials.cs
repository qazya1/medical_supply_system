using System.Security.Cryptography;
using MedicationSystem.Server.Domain;

namespace MedicationSystem.Server.Managers;

public static class UserCredentials
{
    public static T Create<T>(string phone, string firstName, string lastName, string? patronymic, string password)
        where T : User, new()
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return new T
        {
            Phone = NormalizePhone(phone),
            FirstName = firstName,
            LastName = lastName,
            Patronymic = patronymic,
            FullNameNormalized = NormalizeName(lastName, firstName, patronymic),
            Salt = Convert.ToBase64String(salt),
            PasswordHash = Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(password, salt, 210_000, HashAlgorithmName.SHA256, 32))
        };
    }

    public static string NormalizePhone(string phone) => new(phone.Where(char.IsDigit).ToArray());

    public static string NormalizeName(string lastName, string firstName, string? patronymic) =>
        string.Join(" ", new[] { lastName, firstName, patronymic }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => string.Join(" ", x!.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            .Select(x => x.ToUpperInvariant()));
}
