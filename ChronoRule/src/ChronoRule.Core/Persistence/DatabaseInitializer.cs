using System.Globalization;
using System.IO;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using Microsoft.Data.Sqlite;

namespace ChronoRule.Core.Persistence;

public sealed class DatabaseInitializer
{
    public const int LatestSchemaVersion = 7;

    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly IAppLogger _logger;

    public string? LastPreMigrationBackupPath { get; private set; }

    public DatabaseInitializer(SqliteConnectionFactory connectionFactory, IAppLogger logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        int currentVersion;
        await using (var connection = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false))
        {
            await using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = """
                    CREATE TABLE IF NOT EXISTS SchemaVersion (
                        Version INTEGER PRIMARY KEY,
                        AppliedAtUtc TEXT NOT NULL
                    );
                    """;
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            currentVersion = await GetCurrentVersionAsync(connection, ct).ConfigureAwait(false);
        }

        // Create automatic pre-migration backup when upgrading an existing database (v1/v2/v3 -> v4)
        string? backupPath = null;
        if (currentVersion > 0 && currentVersion < LatestSchemaVersion)
        {
            backupPath = await CreatePreMigrationBackupAsync(currentVersion, ct).ConfigureAwait(false);
            LastPreMigrationBackupPath = backupPath;
        }

        try
        {
            await using var connection = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);

            if (currentVersion < 1)
            {
                await ApplyMigrationV1Async(connection, ct).ConfigureAwait(false);
                await SeedDefaultCategoriesAsync(connection, ct).ConfigureAwait(false);
                await RecordVersionAsync(connection, 1, ct).ConfigureAwait(false);
                _logger.Info(nameof(DatabaseInitializer), "Esquema SQLite v1 aplicado e inicializado correctamente.");
            }

            if (currentVersion < 2)
            {
                await ApplyMigrationV2Async(connection, ct).ConfigureAwait(false);
                await RecordVersionAsync(connection, 2, ct).ConfigureAwait(false);
                _logger.Info(nameof(DatabaseInitializer), "Migración SQLite v2 (identificadores únicos de pestañas y condiciones avanzadas) aplicada.");
            }

            if (currentVersion < 3)
            {
                await RecordVersionAsync(connection, 3, ct).ConfigureAwait(false);
                _logger.Info(nameof(DatabaseInitializer), "Marca de esquema SQLite v3 registrada.");
            }

            if (currentVersion < 4)
            {
                await ApplyMigrationV4Async(connection, ct).ConfigureAwait(false);
                await RecordVersionAsync(connection, 4, ct).ConfigureAwait(false);
                _logger.Info(nameof(DatabaseInitializer), "Migración SQLite v4 (índices, resúmenes diarios precalculados y tabla de archivado) aplicada.");
            }

            if (currentVersion < 5)
            {
                await ApplyMigrationV5Async(connection, ct).ConfigureAwait(false);
                await RecordVersionAsync(connection, 5, ct).ConfigureAwait(false);
                _logger.Info(nameof(DatabaseInitializer), "Migración SQLite v5 (variables persistentes, prioridades/flujos de reglas y traza enriquecida) aplicada.");
            }

            if (currentVersion < 6)
            {
                await ApplyMigrationV6Async(connection, ct).ConfigureAwait(false);
                await RecordVersionAsync(connection, 6, ct).ConfigureAwait(false);
                _logger.Info(nameof(DatabaseInitializer), "Migración SQLite v6 (perfiles de contexto y reglas de activación automática) aplicada.");
            }

            if (currentVersion < 7)
            {
                await ApplyMigrationV7Async(connection, ct).ConfigureAwait(false);
                await RecordVersionAsync(connection, 7, ct).ConfigureAwait(false);
                _logger.Info(nameof(DatabaseInitializer), "Migración SQLite v7 (aprobación segura de complementos y permisos) aplicada.");
            }
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(DatabaseInitializer), $"Falló la migración SQLite desde v{currentVersion}.", ex);
            if (!string.IsNullOrWhiteSpace(backupPath) && File.Exists(backupPath))
            {
                await TryRestorePreMigrationBackupAsync(backupPath).ConfigureAwait(false);
            }
            throw;
        }
    }

    private async Task<string?> CreatePreMigrationBackupAsync(int currentVersion, CancellationToken ct)
    {
        try
        {
            var dbPath = _connectionFactory.DatabasePath;
            var baseDir = Path.GetDirectoryName(dbPath) ?? AppContext.BaseDirectory;
            var backupsDir = Path.Combine(baseDir, "Backups");
            Directory.CreateDirectory(backupsDir);

            var backupPath = Path.Combine(
                backupsDir,
                $"pre-migration-v{currentVersion}-to-v{LatestSchemaVersion}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.db");

            await using var sourceConn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
            await using (var walCmd = sourceConn.CreateCommand())
            {
                walCmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await walCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await using var destConn = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = backupPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false
            }.ToString());
            await destConn.OpenAsync(ct).ConfigureAwait(false);

            sourceConn.BackupDatabase(destConn);
            _logger.Info(nameof(DatabaseInitializer), $"Copia de seguridad previa a la migración creada en: {backupPath}");
            return backupPath;
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(DatabaseInitializer), $"No se pudo crear backup previo a migración: {ex.Message}");
            return null;
        }
    }

    private async Task TryRestorePreMigrationBackupAsync(string backupPath)
    {
        try
        {
            SqliteConnection.ClearAllPools();
            await Task.Delay(100).ConfigureAwait(false);
            File.Copy(backupPath, _connectionFactory.DatabasePath, overwrite: true);

            var walFile = _connectionFactory.DatabasePath + "-wal";
            var shmFile = _connectionFactory.DatabasePath + "-shm";
            if (File.Exists(walFile)) File.Delete(walFile);
            if (File.Exists(shmFile)) File.Delete(shmFile);

            _logger.Warning(nameof(DatabaseInitializer), $"Base de datos revertida al respaldo previo: {backupPath}");
        }
        catch (Exception restoreEx)
        {
            _logger.Error(nameof(DatabaseInitializer), "Error al intentar revertir el respaldo previo a la migración.", restoreEx);
        }
    }

    private static async Task ApplyMigrationV2Async(SqliteConnection connection, CancellationToken ct)
    {
        await EnsureColumnExistsAsync(connection, "ActivitySessions", "TabIdentifier", "TEXT NULL", ct).ConfigureAwait(false);
        await EnsureColumnExistsAsync(connection, "AutomationRules", "ConditionMatchMode", "INTEGER NOT NULL DEFAULT 0", ct).ConfigureAwait(false);
        await EnsureColumnExistsAsync(connection, "RuleExecutionLogs", "ContextProcessName", "TEXT NULL", ct).ConfigureAwait(false);
        await EnsureColumnExistsAsync(connection, "RuleExecutionLogs", "ContextWindowTitle", "TEXT NULL", ct).ConfigureAwait(false);
        await EnsureColumnExistsAsync(connection, "RuleExecutionLogs", "ContextTabId", "TEXT NULL", ct).ConfigureAwait(false);
    }

    private static async Task ApplyMigrationV4Async(SqliteConnection connection, CancellationToken ct)
    {
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                CREATE INDEX IF NOT EXISTS IX_ActivitySessions_StartTime
                    ON ActivitySessions (StartTimeUtc);

                CREATE INDEX IF NOT EXISTS IX_ActivitySessions_EndStart
                    ON ActivitySessions (EndTimeUtc, StartTimeUtc);

                CREATE INDEX IF NOT EXISTS IX_ActivitySessions_AppRange
                    ON ActivitySessions (ApplicationId, StartTimeUtc, EndTimeUtc);

                CREATE INDEX IF NOT EXISTS IX_DetectedApplications_Category
                    ON DetectedApplications (CategoryId, IsExcluded);

                CREATE TABLE IF NOT EXISTS DailyActivitySummaries (
                    DateLocal TEXT NOT NULL,
                    ApplicationId INTEGER NOT NULL,
                    IsIdle INTEGER NOT NULL DEFAULT 0,
                    TotalSeconds INTEGER NOT NULL DEFAULT 0,
                    SessionCount INTEGER NOT NULL DEFAULT 0,
                    IsArchivedDay INTEGER NOT NULL DEFAULT 0,
                    UpdatedAtUtc TEXT NOT NULL,
                    PRIMARY KEY (DateLocal, ApplicationId, IsIdle),
                    FOREIGN KEY (ApplicationId) REFERENCES DetectedApplications(Id) ON DELETE CASCADE
                );

                CREATE INDEX IF NOT EXISTS IX_DailyActivitySummaries_Date
                    ON DailyActivitySummaries (DateLocal);

                CREATE TABLE IF NOT EXISTS ArchiveBatches (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    CutoffDateLocal TEXT NOT NULL,
                    ArchivedSessionsCount INTEGER NOT NULL,
                    ArchiveFilePath TEXT NULL,
                    CreatedAtUtc TEXT NOT NULL
                );
                """;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        // Backfill DailyActivitySummaries accurately using local-time clipping from existing sessions
        await BackfillDailySummariesAsync(connection, tx, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    private static async Task BackfillDailySummariesAsync(SqliteConnection connection, SqliteTransaction tx, CancellationToken ct)
    {
        var sessions = new List<(long AppId, bool IsIdle, DateTime StartUtc, DateTime EndUtc)>();
        await using (var select = connection.CreateCommand())
        {
            select.Transaction = tx;
            select.CommandText = "SELECT ApplicationId, IsIdle, StartTimeUtc, EndTimeUtc FROM ActivitySessions WHERE DurationSeconds > 0;";
            await using var reader = await select.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var start = DateTime.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
                var end = DateTime.Parse(reader.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
                sessions.Add((reader.GetInt64(0), reader.GetInt32(1) == 1, start, end));
            }
        }

        if (sessions.Count == 0)
        {
            return;
        }

        var buckets = new Dictionary<(string DateLocal, long AppId, bool IsIdle), (long Seconds, int Count)>();
        foreach (var s in sessions)
        {
            var startLocal = s.StartUtc.ToLocalTime();
            var endLocal = s.EndUtc.ToLocalTime();
            if (endLocal <= startLocal) continue;

            for (var day = startLocal.Date; day <= endLocal.Date; day = day.AddDays(1))
            {
                var dayStartUtc = day.ToUniversalTime();
                var dayEndUtc = day.AddDays(1).ToUniversalTime();
                var effStart = s.StartUtc > dayStartUtc ? s.StartUtc : dayStartUtc;
                var effEnd = s.EndUtc < dayEndUtc ? s.EndUtc : dayEndUtc;
                if (effEnd <= effStart) continue;

                long secs = Math.Max(1, (long)Math.Round((effEnd - effStart).TotalSeconds));
                var key = (day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), s.AppId, s.IsIdle);
                buckets.TryGetValue(key, out var acc);
                buckets[key] = (acc.Seconds + secs, acc.Count + 1);
            }
        }

        string nowIso = DateTime.UtcNow.ToString("O");
        await using var insert = connection.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT OR REPLACE INTO DailyActivitySummaries
                (DateLocal, ApplicationId, IsIdle, TotalSeconds, SessionCount, IsArchivedDay, UpdatedAtUtc)
            VALUES ($date, $appId, $idle, $secs, $cnt, 0, $now);
            """;
        var pDate = insert.Parameters.Add("$date", SqliteType.Text);
        var pApp = insert.Parameters.Add("$appId", SqliteType.Integer);
        var pIdle = insert.Parameters.Add("$idle", SqliteType.Integer);
        var pSecs = insert.Parameters.Add("$secs", SqliteType.Integer);
        var pCnt = insert.Parameters.Add("$cnt", SqliteType.Integer);
        insert.Parameters.AddWithValue("$now", nowIso);

        foreach (var kv in buckets)
        {
            pDate.Value = kv.Key.DateLocal;
            pApp.Value = kv.Key.AppId;
            pIdle.Value = kv.Key.IsIdle ? 1 : 0;
            pSecs.Value = kv.Value.Seconds;
            pCnt.Value = kv.Value.Count;
            await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task EnsureColumnExistsAsync(
        SqliteConnection connection,
        string tableName,
        string columnName,
        string columnDefinition,
        CancellationToken ct)
    {
        bool exists = false;
        await using (var checkCmd = connection.CreateCommand())
        {
            checkCmd.CommandText = $"PRAGMA table_info({tableName});";
            await using var reader = await checkCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var col = reader.GetString(1);
                if (string.Equals(col, columnName, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
        }

        if (!exists)
        {
            await using var alterCmd = connection.CreateCommand();
            alterCmd.CommandText = $"ALTER TABLE {tableName} ADD COLUMN {columnName} {columnDefinition};";
            await alterCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task ApplyMigrationV5Async(SqliteConnection connection, CancellationToken ct)
    {
        await EnsureColumnExistsAsync(connection, "AutomationRules", "Priority", "INTEGER NOT NULL DEFAULT 50", ct).ConfigureAwait(false);
        await EnsureColumnExistsAsync(connection, "AutomationRules", "IgnoreQuietHours", "INTEGER NOT NULL DEFAULT 0", ct).ConfigureAwait(false);
        await EnsureColumnExistsAsync(connection, "AutomationRules", "BypassGlobalRateLimit", "INTEGER NOT NULL DEFAULT 0", ct).ConfigureAwait(false);
        await EnsureColumnExistsAsync(connection, "AutomationRules", "FlowStepsJson", "TEXT NULL", ct).ConfigureAwait(false);
        await EnsureColumnExistsAsync(connection, "AutomationRules", "FinallyActionsJson", "TEXT NULL", ct).ConfigureAwait(false);

        await EnsureColumnExistsAsync(connection, "RuleExecutionLogs", "ExecutionTraceJson", "TEXT NULL", ct).ConfigureAwait(false);
        await EnsureColumnExistsAsync(connection, "RuleExecutionLogs", "ConditionTraceJson", "TEXT NULL", ct).ConfigureAwait(false);
        await EnsureColumnExistsAsync(connection, "RuleExecutionLogs", "HasUndoableActions", "INTEGER NOT NULL DEFAULT 0", ct).ConfigureAwait(false);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS AutomationVariables (
                CompositeKey TEXT PRIMARY KEY,
                Scope INTEGER NOT NULL,
                RuleId TEXT NULL,
                KeyName TEXT NOT NULL,
                DataType INTEGER NOT NULL,
                Value TEXT NOT NULL,
                DayKey TEXT NULL,
                UpdatedUtc TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_AutomationVariables_ScopeRule
                ON AutomationVariables (Scope, RuleId);
            """;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task ApplyMigrationV6Async(SqliteConnection connection, CancellationToken ct)
    {
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS ContextProfiles (
                    Id TEXT PRIMARY KEY,
                    Name TEXT NOT NULL UNIQUE,
                    Description TEXT NOT NULL DEFAULT '',
                    ColorHex TEXT NOT NULL DEFAULT '#6366F1',
                    IsDefault INTEGER NOT NULL DEFAULT 0,
                    IsEnabled INTEGER NOT NULL DEFAULT 1,
                    SuppressNotifications INTEGER NOT NULL DEFAULT 0,
                    WindowLayoutPreset INTEGER NOT NULL DEFAULT 4,
                    AutoMatchWifiSsids TEXT NOT NULL DEFAULT '',
                    AutoMatchProcessNames TEXT NOT NULL DEFAULT '',
                    AutoMatchOnlyOnBattery INTEGER NOT NULL DEFAULT 0,
                    AutoMatchRequiresExternalMonitor INTEGER NOT NULL DEFAULT 0,
                    AutoMatchCameraOrMicActive INTEGER NOT NULL DEFAULT 0,
                    AutoMatchTimeStart TEXT NOT NULL DEFAULT '',
                    AutoMatchTimeEnd TEXT NOT NULL DEFAULT '',
                    CreatedUtc TEXT NOT NULL,
                    UpdatedUtc TEXT NOT NULL
                );
                """;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using var checkCmd = connection.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(*) FROM ContextProfiles;";
        if (Convert.ToInt64(await checkCmd.ExecuteScalarAsync(ct).ConfigureAwait(false)) > 0)
        {
            return;
        }

        var now = DateTime.UtcNow.ToString("O");
        var starterProfiles = new[]
        {
            new ContextProfile
            {
                Id = Guid.Parse("11111111-1111-1111-1111-111111111101"),
                Name = "Trabajo / Deep Work",
                Description = "Modo enfoque para programación, oficina o tareas principales.",
                ColorHex = "#6366F1",
                IsDefault = true,
                WindowLayoutPreset = Models.WindowLayoutPreset.LeftHalf,
                AutoMatchProcessNames = "code, devenv, rider64"
            },
            new ContextProfile
            {
                Id = Guid.Parse("11111111-1111-1111-1111-111111111102"),
                Name = "Estudio",
                Description = "Lectura, cursada y bloques sin distracciones.",
                ColorHex = "#0EA5E9",
                WindowLayoutPreset = Models.WindowLayoutPreset.CenterFocus,
                AutoMatchProcessNames = "obsidian, anki, acrobat"
            },
            new ContextProfile
            {
                Id = Guid.Parse("11111111-1111-1111-1111-111111111103"),
                Name = "Reunión / Llamada",
                Description = "Silencia alertas cuando se activa cámara o micrófono.",
                ColorHex = "#10B981",
                SuppressNotifications = true,
                WindowLayoutPreset = Models.WindowLayoutPreset.CenterFocus,
                AutoMatchCameraOrMicActive = true,
                AutoMatchProcessNames = "zoom, teams, ms-teams, meet"
            },
            new ContextProfile
            {
                Id = Guid.Parse("11111111-1111-1111-1111-111111111104"),
                Name = "Modo Batería / Viaje",
                Description = "Perfil liviano al desconectar el cargador.",
                ColorHex = "#F59E0B",
                WindowLayoutPreset = Models.WindowLayoutPreset.CenterFocus,
                AutoMatchOnlyOnBattery = true
            }
        };

        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        foreach (var p in starterProfiles)
        {
            await using var ins = connection.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT OR IGNORE INTO ContextProfiles
                    (Id, Name, Description, ColorHex, IsDefault, IsEnabled, SuppressNotifications, WindowLayoutPreset,
                     AutoMatchWifiSsids, AutoMatchProcessNames, AutoMatchOnlyOnBattery, AutoMatchRequiresExternalMonitor,
                     AutoMatchCameraOrMicActive, AutoMatchTimeStart, AutoMatchTimeEnd, CreatedUtc, UpdatedUtc)
                VALUES
                    ($id, $name, $desc, $color, $def, 1, $sup, $layout,
                     '', $procs, $bat, $mon, $media, '', '', $now, $now);
                """;
            ins.Parameters.AddWithValue("$id", p.Id.ToString());
            ins.Parameters.AddWithValue("$name", p.Name);
            ins.Parameters.AddWithValue("$desc", p.Description);
            ins.Parameters.AddWithValue("$color", p.ColorHex);
            ins.Parameters.AddWithValue("$def", p.IsDefault ? 1 : 0);
            ins.Parameters.AddWithValue("$sup", p.SuppressNotifications ? 1 : 0);
            ins.Parameters.AddWithValue("$layout", (int)p.WindowLayoutPreset);
            ins.Parameters.AddWithValue("$procs", p.AutoMatchProcessNames);
            ins.Parameters.AddWithValue("$bat", p.AutoMatchOnlyOnBattery ? 1 : 0);
            ins.Parameters.AddWithValue("$mon", p.AutoMatchRequiresExternalMonitor ? 1 : 0);
            ins.Parameters.AddWithValue("$media", p.AutoMatchCameraOrMicActive ? 1 : 0);
            ins.Parameters.AddWithValue("$now", now);
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    private static async Task ApplyMigrationV7Async(SqliteConnection connection, CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS PluginApprovals (
                PluginId TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                Version TEXT NOT NULL,
                ManifestSha256 TEXT NOT NULL,
                Status INTEGER NOT NULL DEFAULT 0,
                ApprovedPermissionsJson TEXT NOT NULL DEFAULT '[]',
                ApprovedAtUtc TEXT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );
            """;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<int> GetCurrentVersionAsync(SqliteConnection connection, CancellationToken ct)
    {
        int version = 0;
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT COALESCE(MAX(Version), 0) FROM SchemaVersion;";
            version = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        }

        if (version > 0)
        {
            return version;
        }

        await using var legacyCheck = connection.CreateCommand();
        legacyCheck.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='SchemaInfo';";
        if (Convert.ToInt32(await legacyCheck.ExecuteScalarAsync(ct).ConfigureAwait(false)) > 0)
        {
            await using var readLegacy = connection.CreateCommand();
            readLegacy.CommandText = "SELECT COALESCE(MAX(Version), 0) FROM SchemaInfo;";
            version = Convert.ToInt32(await readLegacy.ExecuteScalarAsync(ct).ConfigureAwait(false));
        }

        return version;
    }

    private static async Task RecordVersionAsync(SqliteConnection connection, int version, CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO SchemaVersion (Version, AppliedAtUtc) VALUES ($version, $applied);";
        cmd.Parameters.AddWithValue("$version", version);
        cmd.Parameters.AddWithValue("$applied", DateTime.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task ApplyMigrationV1Async(SqliteConnection connection, CancellationToken ct)
    {
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS Categories (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL UNIQUE,
                ColorHex TEXT NOT NULL,
                IsDefault INTEGER NOT NULL DEFAULT 0,
                SortOrder INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS DetectedApplications (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ProcessName TEXT NOT NULL UNIQUE,
                DisplayName TEXT NOT NULL,
                ExecutablePath TEXT NOT NULL DEFAULT '',
                CategoryId INTEGER NOT NULL,
                FirstSeenUtc TEXT NOT NULL,
                LastSeenUtc TEXT NOT NULL,
                IsExcluded INTEGER NOT NULL DEFAULT 0,
                FOREIGN KEY (CategoryId) REFERENCES Categories(Id)
            );

            CREATE TABLE IF NOT EXISTS ActivitySessions (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ApplicationId INTEGER NOT NULL,
                WindowTitle TEXT NULL,
                StartTimeUtc TEXT NOT NULL,
                EndTimeUtc TEXT NOT NULL,
                DurationSeconds INTEGER NOT NULL,
                State INTEGER NOT NULL,
                IsIdle INTEGER NOT NULL DEFAULT 0,
                FOREIGN KEY (ApplicationId) REFERENCES DetectedApplications(Id)
            );

            CREATE INDEX IF NOT EXISTS IX_ActivitySessions_Range
                ON ActivitySessions (StartTimeUtc, EndTimeUtc);

            CREATE INDEX IF NOT EXISTS IX_ActivitySessions_App
                ON ActivitySessions (ApplicationId);

            CREATE INDEX IF NOT EXISTS IX_ActivitySessions_State
                ON ActivitySessions (State);

            CREATE TABLE IF NOT EXISTS AutomationRules (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                Description TEXT NOT NULL DEFAULT '',
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                CooldownSeconds INTEGER NOT NULL DEFAULT 30,
                StopOnActionError INTEGER NOT NULL DEFAULT 1,
                TriggerJson TEXT NOT NULL,
                ConditionsJson TEXT NOT NULL,
                ActionsJson TEXT NOT NULL,
                LastExecutedUtc TEXT NULL,
                NextScheduledExecutionUtc TEXT NULL,
                CreatedUtc TEXT NOT NULL,
                UpdatedUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS RuleExecutionLogs (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                RuleId TEXT NOT NULL,
                RuleName TEXT NOT NULL,
                TriggerSource TEXT NOT NULL,
                ExecutedAtUtc TEXT NOT NULL,
                ActionPerformed TEXT NOT NULL,
                ResultMessage TEXT NOT NULL,
                Status INTEGER NOT NULL,
                ErrorMessage TEXT NULL,
                DurationMs INTEGER NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_RuleExecutionLogs_ExecutedAt
                ON RuleExecutionLogs (ExecutedAtUtc DESC);

            CREATE INDEX IF NOT EXISTS IX_RuleExecutionLogs_RuleId
                ON RuleExecutionLogs (RuleId);
            """;

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    private static async Task SeedDefaultCategoriesAsync(SqliteConnection connection, CancellationToken ct)
    {
        var defaults = new (string Name, string ColorHex, bool IsDefault, int SortOrder)[]
        {
            ("Estudio", "#2563EB", false, 1),
            ("Trabajo", "#0D9488", false, 2),
            ("Productividad", "#7C3AED", false, 3),
            ("Navegación", "#0284C7", false, 4),
            ("Entretenimiento", "#EA580C", false, 5),
            ("Gaming", "#DC2626", false, 6),
            ("Comunicación", "#16A34A", false, 7),
            ("Otros", "#64748B", true, 99)
        };

        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        foreach (var cat in defaults)
        {
            await using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR IGNORE INTO Categories (Name, ColorHex, IsDefault, SortOrder)
                VALUES ($name, $color, $isDefault, $sortOrder);
                """;
            cmd.Parameters.AddWithValue("$name", cat.Name);
            cmd.Parameters.AddWithValue("$color", cat.ColorHex);
            cmd.Parameters.AddWithValue("$isDefault", cat.IsDefault ? 1 : 0);
            cmd.Parameters.AddWithValue("$sortOrder", cat.SortOrder);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
    }
}
