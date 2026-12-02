using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Extensions;
using CloudShell.Abstractions.Logs;
using CloudShell.Abstractions.Usage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Data;

namespace CloudShell.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    private const string EfCoreProductVersion = "11.0.0-preview.4.26230.115";
    private const string CloudShellInitialMigrationId = "20260606102257_InitialCreate";
    private const string IdentityInitialMigrationId = "20260606102306_InitialCreate";
    private const string MigrationsHistoryTable = "__EFMigrationsHistory";

    public static IServiceCollection AddCloudShellPersistence(
        this IServiceCollection services,
        CloudShellPersistenceOptions persistenceOptions) =>
        services.AddCloudShellPersistence(
            persistenceOptions,
            new BuiltInIdentityPersistenceOptions
            {
                Provider = persistenceOptions.Provider,
                ConnectionString = persistenceOptions.IdentityConnectionString
            });

    public static IServiceCollection AddCloudShellPersistence(
        this IServiceCollection services,
        CloudShellPersistenceOptions persistenceOptions,
        BuiltInIdentityPersistenceOptions identityPersistenceOptions)
    {
        ValidateSeparatePersistenceStores(persistenceOptions, identityPersistenceOptions);

        services.AddPooledDbContextFactory<CloudShellDbContext>(
            options => ConfigureProvider(
                options,
                persistenceOptions.Provider,
                persistenceOptions.ConnectionString));
        services.AddDbContext<CloudShellIdentityDbContext>(
            options => ConfigureProvider(
                options,
                identityPersistenceOptions.Provider,
                identityPersistenceOptions.ConnectionString));
        services.AddSingleton<EfCoreResourceStore>();
        services.AddSingleton<IResourceRuntimeIntentStore>(sp => sp.GetRequiredService<EfCoreResourceStore>());
        services.AddSingleton<EfCoreExtensionActivationStore>();
        services.AddSingleton<EfCoreResourceHealthStore>();
        services.AddSingleton<EfCoreTelemetryTraceStore>();
        services.AddSingleton<EfCoreTelemetryMetricStore>();
        services.AddSingleton<EfCoreUsageStore>();
        services.TryAddSingleton<IResourceEventStore, EfCoreResourceEventStore>();
        services.TryAddSingleton<IResourceEventSink>(
            serviceProvider => serviceProvider.GetRequiredService<IResourceEventStore>());
        services.AddSingleton<IResourceRegistrationStore>(
            serviceProvider => serviceProvider.GetRequiredService<EfCoreResourceStore>());
        services.AddSingleton<IResourceGroupStore>(
            serviceProvider => serviceProvider.GetRequiredService<EfCoreResourceStore>());
        services.AddSingleton<ICloudShellExtensionActivationStore>(
            serviceProvider => serviceProvider.GetRequiredService<EfCoreExtensionActivationStore>());

        return services;
    }

    public static void InitializeCloudShellDatabase(
        this IServiceProvider services,
        bool initializeIdentityStore)
    {
        using var scope = services.CreateScope();
        var contextFactory = scope.ServiceProvider
            .GetRequiredService<IDbContextFactory<CloudShellDbContext>>();
        using var context = contextFactory.CreateDbContext();
        MigrateDatabase(
            context,
            CloudShellInitialMigrationId,
            "ResourceGroups");
        EnsureCloudShellRuntimeTables(context);

        if (!initializeIdentityStore)
        {
            return;
        }

        var identityContext = scope.ServiceProvider
            .GetRequiredService<CloudShellIdentityDbContext>();
        MigrateDatabase(
            identityContext,
            IdentityInitialMigrationId,
            "AspNetUsers");
    }

    private static void MigrateDatabase(
        DbContext context,
        string initialMigrationId,
        string baselineTableName)
    {
        var databaseCreator = context.GetService<IRelationalDatabaseCreator>();
        if (databaseCreator.Exists() &&
            databaseCreator.HasTables() &&
            !TableExists(context, MigrationsHistoryTable) &&
            TableExists(context, baselineTableName))
        {
            BaselineInitialMigration(context, initialMigrationId);
        }

        context.Database.Migrate();
    }

    private static void EnsureCloudShellRuntimeTables(DbContext context)
    {
        EnsureExtensionActivationsTable(context);
        EnsureResourceEventsTable(context);
        EnsureResourceHealthSnapshotsTable(context);
    }

    private static void EnsureExtensionActivationsTable(DbContext context)
    {
        if (TableExists(context, "ExtensionActivations"))
        {
            return;
        }

        if (context.Database.IsSqlite())
        {
            context.Database.ExecuteSqlRaw("""
                CREATE TABLE IF NOT EXISTS "ExtensionActivations" (
                    "ExtensionId" TEXT NOT NULL CONSTRAINT "PK_ExtensionActivations" PRIMARY KEY,
                    "State" TEXT NOT NULL,
                    "UpdatedAt" INTEGER NOT NULL,
                    "UpdatedBy" TEXT NULL
                );
                """);
            return;
        }

        if (context.Database.IsSqlServer())
        {
            context.Database.ExecuteSqlRaw("""
                IF OBJECT_ID(N'[dbo].[ExtensionActivations]', N'U') IS NULL
                BEGIN
                    CREATE TABLE [ExtensionActivations] (
                        [ExtensionId] nvarchar(200) NOT NULL,
                        [State] nvarchar(50) NOT NULL,
                        [UpdatedAt] bigint NOT NULL,
                        [UpdatedBy] nvarchar(200) NULL,
                        CONSTRAINT [PK_ExtensionActivations] PRIMARY KEY ([ExtensionId])
                    );
                END;
                """);
            return;
        }

        throw new InvalidOperationException(
            $"Unsupported persistence provider '{context.Database.ProviderName}'.");
    }

    private static void EnsureResourceEventsTable(DbContext context)
    {
        if (TableExists(context, "ResourceEvents"))
        {
            EnsureResourceEventsColumns(context);
            return;
        }

        if (context.Database.IsSqlite())
        {
            context.Database.ExecuteSqlRaw("""
                CREATE TABLE IF NOT EXISTS "ResourceEvents" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_ResourceEvents" PRIMARY KEY AUTOINCREMENT,
                    "ResourceId" TEXT NOT NULL,
                    "EventType" TEXT NOT NULL,
                    "Message" TEXT NOT NULL,
                    "Timestamp" INTEGER NOT NULL,
                    "TriggeredBy" TEXT NULL,
                    "Level" TEXT NOT NULL,
                    "TraceId" TEXT NULL,
                    "SpanId" TEXT NULL
                );
                CREATE INDEX IF NOT EXISTS "IX_ResourceEvents_EventType" ON "ResourceEvents" ("EventType");
                CREATE INDEX IF NOT EXISTS "IX_ResourceEvents_ResourceId" ON "ResourceEvents" ("ResourceId");
                CREATE INDEX IF NOT EXISTS "IX_ResourceEvents_TraceId" ON "ResourceEvents" ("TraceId");
                CREATE INDEX IF NOT EXISTS "IX_ResourceEvents_Timestamp" ON "ResourceEvents" ("Timestamp");
                """);
            return;
        }

        if (context.Database.IsSqlServer())
        {
            context.Database.ExecuteSqlRaw("""
                IF OBJECT_ID(N'[dbo].[ResourceEvents]', N'U') IS NULL
                BEGIN
                    CREATE TABLE [ResourceEvents] (
                        [Id] bigint NOT NULL IDENTITY,
                        [ResourceId] nvarchar(500) NOT NULL,
                        [EventType] nvarchar(200) NOT NULL,
                        [Message] nvarchar(4000) NOT NULL,
                        [Timestamp] bigint NOT NULL,
                        [TriggeredBy] nvarchar(500) NULL,
                        [Level] nvarchar(50) NOT NULL,
                        [TraceId] nvarchar(100) NULL,
                        [SpanId] nvarchar(100) NULL,
                        CONSTRAINT [PK_ResourceEvents] PRIMARY KEY ([Id])
                    );
                    CREATE INDEX [IX_ResourceEvents_EventType] ON [ResourceEvents] ([EventType]);
                    CREATE INDEX [IX_ResourceEvents_ResourceId] ON [ResourceEvents] ([ResourceId]);
                    CREATE INDEX [IX_ResourceEvents_TraceId] ON [ResourceEvents] ([TraceId]);
                    CREATE INDEX [IX_ResourceEvents_Timestamp] ON [ResourceEvents] ([Timestamp]);
                END;
                """);
            return;
        }

        throw new InvalidOperationException(
            $"Unsupported persistence provider '{context.Database.ProviderName}'.");
    }

    private static void EnsureResourceEventsColumns(DbContext context)
    {
        EnsureColumn(
            context,
            "ResourceEvents",
            "TraceId",
            sqliteDefinition: "\"TraceId\" TEXT NULL",
            sqlServerDefinition: "[TraceId] nvarchar(100) NULL");
        EnsureColumn(
            context,
            "ResourceEvents",
            "SpanId",
            sqliteDefinition: "\"SpanId\" TEXT NULL",
            sqlServerDefinition: "[SpanId] nvarchar(100) NULL");

        if (context.Database.IsSqlite())
        {
            context.Database.ExecuteSqlRaw("""
                CREATE INDEX IF NOT EXISTS "IX_ResourceEvents_TraceId" ON "ResourceEvents" ("TraceId");
                """);
            return;
        }

        if (context.Database.IsSqlServer())
        {
            context.Database.ExecuteSqlRaw("""
                IF NOT EXISTS (
                    SELECT 1 FROM sys.indexes
                    WHERE name = N'IX_ResourceEvents_TraceId'
                        AND object_id = OBJECT_ID(N'[dbo].[ResourceEvents]', N'U')
                )
                BEGIN
                    CREATE INDEX [IX_ResourceEvents_TraceId] ON [ResourceEvents] ([TraceId]);
                END;
                """);
        }
    }

    private static void EnsureResourceHealthSnapshotsTable(DbContext context)
    {
        if (TableExists(context, "ResourceHealthSnapshots"))
        {
            return;
        }

        if (context.Database.IsSqlite())
        {
            context.Database.ExecuteSqlRaw("""
                CREATE TABLE IF NOT EXISTS "ResourceHealthSnapshots" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_ResourceHealthSnapshots" PRIMARY KEY AUTOINCREMENT,
                    "ResourceId" TEXT NOT NULL,
                    "Status" TEXT NOT NULL,
                    "CheckedAt" INTEGER NOT NULL,
                    "ChecksJson" TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS "IX_ResourceHealthSnapshots_CheckedAt" ON "ResourceHealthSnapshots" ("CheckedAt");
                CREATE INDEX IF NOT EXISTS "IX_ResourceHealthSnapshots_ResourceId" ON "ResourceHealthSnapshots" ("ResourceId");
                """);
            return;
        }

        if (context.Database.IsSqlServer())
        {
            context.Database.ExecuteSqlRaw("""
                IF OBJECT_ID(N'[dbo].[ResourceHealthSnapshots]', N'U') IS NULL
                BEGIN
                    CREATE TABLE [ResourceHealthSnapshots] (
                        [Id] bigint NOT NULL IDENTITY,
                        [ResourceId] nvarchar(500) NOT NULL,
                        [Status] nvarchar(50) NOT NULL,
                        [CheckedAt] bigint NOT NULL,
                        [ChecksJson] nvarchar(max) NOT NULL,
                        CONSTRAINT [PK_ResourceHealthSnapshots] PRIMARY KEY ([Id])
                    );
                    CREATE INDEX [IX_ResourceHealthSnapshots_CheckedAt] ON [ResourceHealthSnapshots] ([CheckedAt]);
                    CREATE INDEX [IX_ResourceHealthSnapshots_ResourceId] ON [ResourceHealthSnapshots] ([ResourceId]);
                END;
                """);
            return;
        }

        throw new InvalidOperationException(
            $"Unsupported persistence provider '{context.Database.ProviderName}'.");
    }

    private static void EnsureColumn(
        DbContext context,
        string tableName,
        string columnName,
        string sqliteDefinition,
        string sqlServerDefinition)
    {
        if (ColumnExists(context, tableName, columnName))
        {
            return;
        }

        if (context.Database.IsSqlite())
        {
            var sql = string.Concat(
                "ALTER TABLE \"",
                tableName,
                "\" ADD COLUMN ",
                sqliteDefinition,
                ";");
            context.Database.ExecuteSqlRaw(sql);
            return;
        }

        if (context.Database.IsSqlServer())
        {
            var sql = string.Concat(
                "ALTER TABLE [",
                tableName,
                "] ADD ",
                sqlServerDefinition,
                ";");
            context.Database.ExecuteSqlRaw(sql);
            return;
        }

        throw new InvalidOperationException(
            $"Unsupported persistence provider '{context.Database.ProviderName}'.");
    }

    private static void BaselineInitialMigration(
        DbContext context,
        string initialMigrationId)
    {
        if (context.Database.IsSqlite())
        {
            context.Database.ExecuteSqlRaw("""
                CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
                    "MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
                    "ProductVersion" TEXT NOT NULL
                );
                """);
            context.Database.ExecuteSql($"""
                INSERT OR IGNORE INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
                VALUES ({initialMigrationId}, {EfCoreProductVersion});
                """);
            return;
        }

        if (context.Database.IsSqlServer())
        {
            context.Database.ExecuteSqlRaw("""
                IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
                BEGIN
                    CREATE TABLE [__EFMigrationsHistory] (
                        [MigrationId] nvarchar(150) NOT NULL,
                        [ProductVersion] nvarchar(32) NOT NULL,
                        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
                    );
                END;
                """);
            context.Database.ExecuteSql($"""
                IF NOT EXISTS (
                    SELECT 1 FROM [__EFMigrationsHistory]
                    WHERE [MigrationId] = {initialMigrationId}
                )
                BEGIN
                    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
                    VALUES ({initialMigrationId}, {EfCoreProductVersion});
                END;
                """);
            return;
        }

        throw new InvalidOperationException(
            $"Unsupported persistence provider '{context.Database.ProviderName}'.");
    }

    private static bool TableExists(DbContext context, string tableName)
    {
        var connection = context.Database.GetDbConnection();
        var closeConnection = connection.State != ConnectionState.Open;
        if (closeConnection)
        {
            connection.Open();
        }

        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = context.Database.IsSqlite()
                ? """
                    SELECT COUNT(*)
                    FROM sqlite_master
                    WHERE type = 'table' AND name = @tableName;
                    """
                : """
                    SELECT COUNT(*)
                    FROM INFORMATION_SCHEMA.TABLES
                    WHERE TABLE_NAME = @tableName;
                    """;
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@tableName";
            parameter.Value = tableName;
            command.Parameters.Add(parameter);

            var result = command.ExecuteScalar();
            return Convert.ToInt32(result) > 0;
        }
        finally
        {
            if (closeConnection)
            {
                connection.Close();
            }
        }
    }

    private static bool ColumnExists(DbContext context, string tableName, string columnName)
    {
        var connection = context.Database.GetDbConnection();
        var closeConnection = connection.State != ConnectionState.Open;
        if (closeConnection)
        {
            connection.Open();
        }

        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = context.Database.IsSqlite()
                ? """
                    SELECT COUNT(*)
                    FROM pragma_table_info(@tableName)
                    WHERE name = @columnName;
                    """
                : """
                    SELECT COUNT(*)
                    FROM INFORMATION_SCHEMA.COLUMNS
                    WHERE TABLE_NAME = @tableName AND COLUMN_NAME = @columnName;
                    """;
            var tableParameter = command.CreateParameter();
            tableParameter.ParameterName = "@tableName";
            tableParameter.Value = tableName;
            command.Parameters.Add(tableParameter);

            var columnParameter = command.CreateParameter();
            columnParameter.ParameterName = "@columnName";
            columnParameter.Value = columnName;
            command.Parameters.Add(columnParameter);

            var result = command.ExecuteScalar();
            return Convert.ToInt32(result) > 0;
        }
        finally
        {
            if (closeConnection)
            {
                connection.Close();
            }
        }
    }

    private static void ConfigureProvider(
        DbContextOptionsBuilder options,
        string provider,
        string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            options.UseSqlite(connectionString);
            return;
        }

        if (provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase) ||
            provider.Equals("Mssql", StringComparison.OrdinalIgnoreCase))
        {
            options.UseSqlServer(connectionString);
            return;
        }

        throw new InvalidOperationException(
            $"Unsupported persistence provider '{provider}'. Use 'Sqlite' or 'SqlServer'.");
    }

    private static void ValidateSeparatePersistenceStores(
        CloudShellPersistenceOptions persistenceOptions,
        BuiltInIdentityPersistenceOptions identityPersistenceOptions)
    {
        if (string.Equals(
                persistenceOptions.Provider,
                identityPersistenceOptions.Provider,
                StringComparison.OrdinalIgnoreCase) &&
            string.Equals(
                NormalizeConnectionString(persistenceOptions.ConnectionString),
                NormalizeConnectionString(identityPersistenceOptions.ConnectionString),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Resource Manager persistence and built-in identity persistence must use separate databases.");
        }
    }

    private static string NormalizeConnectionString(string connectionString) =>
        connectionString.Trim().TrimEnd(';');
}
