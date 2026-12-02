using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MedicationSystem.Server.Data;

public sealed class MedicalDbContextFactory : IDesignTimeDbContextFactory<MedicalDbContext>
{
    public MedicalDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<MedicalDbContext>()
            .UseSqlite("Data Source=medications.db")
            .Options;
        return new MedicalDbContext(options);
    }
}
