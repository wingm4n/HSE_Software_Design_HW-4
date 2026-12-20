using System.Reflection;
using Dapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace VyshMarket.Database;

public static class DatabaseSetup
{
    public static void AddDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
        string connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Missing ConnectionStrings:Default.");
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
    }

    public static async Task InitializeAsync(this NpgsqlDataSource source, Assembly assembly)
    {
        string resource = assembly.GetName().Name + ".Schema.sql";
        using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException(resource));
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        // One database-wide lock for schema creation only. No user keys are hashed.
        await connection.ExecuteAsync("SELECT pg_advisory_xact_lock(4810)", transaction: transaction);
        await connection.ExecuteAsync(await reader.ReadToEndAsync(), transaction: transaction);
        await connection.ExecuteAsync(Outbox.Schema, transaction: transaction);
        await transaction.CommitAsync();
    }
}
