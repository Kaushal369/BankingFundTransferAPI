using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BankingFundTransfer.Infrastructure.Persistence;

/// <summary>
/// Design-time factory for EF Core CLI commands (e.g., dotnet ef migrations add)
/// so migrations can be generated without a running MySQL container or secrets.
/// </summary>
public sealed class BankingDbContextFactory : IDesignTimeDbContextFactory<BankingDbContext>
{
    public BankingDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<BankingDbContext>();

        // Placeholder connection string used strictly for offline schema model generation.
        var placeholderConnection = "Server=127.0.0.1;Port=3306;Database=banking_fund_transfer;User Id=design_time;Password=design_time;";

        optionsBuilder.UseMySql(
            placeholderConnection,
            new MySqlServerVersion(new Version(8, 4, 0)),
            mysqlOptions =>
            {
                mysqlOptions.MigrationsAssembly(typeof(BankingDbContext).Assembly.FullName);
            });

        return new BankingDbContext(optionsBuilder.Options);
    }
}
