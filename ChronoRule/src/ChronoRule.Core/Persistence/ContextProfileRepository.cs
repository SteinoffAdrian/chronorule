using System.Globalization;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using Microsoft.Data.Sqlite;

namespace ChronoRule.Core.Persistence;

public sealed class ContextProfileRepository : IContextProfileRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public ContextProfileRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<List<ContextProfile>> GetAllAsync(CancellationToken ct = default)
    {
        var list = new List<ContextProfile>();
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Name, Description, ColorHex, IsDefault, IsEnabled, SuppressNotifications,
                   WindowLayoutPreset, AutoMatchWifiSsids, AutoMatchProcessNames,
                   AutoMatchOnlyOnBattery, AutoMatchRequiresExternalMonitor, AutoMatchCameraOrMicActive,
                   AutoMatchTimeStart, AutoMatchTimeEnd, CreatedUtc, UpdatedUtc
            FROM ContextProfiles
            ORDER BY IsDefault DESC, Name ASC;
            """;

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(MapProfile(reader));
        }

        return list;
    }

    public async Task<ContextProfile?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Name, Description, ColorHex, IsDefault, IsEnabled, SuppressNotifications,
                   WindowLayoutPreset, AutoMatchWifiSsids, AutoMatchProcessNames,
                   AutoMatchOnlyOnBattery, AutoMatchRequiresExternalMonitor, AutoMatchCameraOrMicActive,
                   AutoMatchTimeStart, AutoMatchTimeEnd, CreatedUtc, UpdatedUtc
            FROM ContextProfiles
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id.ToString());

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? MapProfile(reader) : null;
    }

    public async Task SaveAsync(ContextProfile profile, CancellationToken ct = default)
    {
        if (profile.Id == Guid.Empty)
        {
            profile.Id = Guid.NewGuid();
        }
        profile.UpdatedUtc = DateTime.UtcNow;

        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

        if (profile.IsDefault)
        {
            await using var clearDefault = conn.CreateCommand();
            clearDefault.Transaction = tx;
            clearDefault.CommandText = "UPDATE ContextProfiles SET IsDefault = 0 WHERE Id <> $id;";
            clearDefault.Parameters.AddWithValue("$id", profile.Id.ToString());
            await clearDefault.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO ContextProfiles
                (Id, Name, Description, ColorHex, IsDefault, IsEnabled, SuppressNotifications,
                 WindowLayoutPreset, AutoMatchWifiSsids, AutoMatchProcessNames,
                 AutoMatchOnlyOnBattery, AutoMatchRequiresExternalMonitor, AutoMatchCameraOrMicActive,
                 AutoMatchTimeStart, AutoMatchTimeEnd, CreatedUtc, UpdatedUtc)
            VALUES
                ($id, $name, $desc, $color, $def, $enabled, $sup,
                 $layout, $wifi, $procs, $bat, $mon, $media,
                 $tStart, $tEnd, $created, $updated)
            ON CONFLICT(Id) DO UPDATE SET
                Name = excluded.Name,
                Description = excluded.Description,
                ColorHex = excluded.ColorHex,
                IsDefault = excluded.IsDefault,
                IsEnabled = excluded.IsEnabled,
                SuppressNotifications = excluded.SuppressNotifications,
                WindowLayoutPreset = excluded.WindowLayoutPreset,
                AutoMatchWifiSsids = excluded.AutoMatchWifiSsids,
                AutoMatchProcessNames = excluded.AutoMatchProcessNames,
                AutoMatchOnlyOnBattery = excluded.AutoMatchOnlyOnBattery,
                AutoMatchRequiresExternalMonitor = excluded.AutoMatchRequiresExternalMonitor,
                AutoMatchCameraOrMicActive = excluded.AutoMatchCameraOrMicActive,
                AutoMatchTimeStart = excluded.AutoMatchTimeStart,
                AutoMatchTimeEnd = excluded.AutoMatchTimeEnd,
                UpdatedUtc = excluded.UpdatedUtc;
            """;

        cmd.Parameters.AddWithValue("$id", profile.Id.ToString());
        cmd.Parameters.AddWithValue("$name", profile.Name.Trim());
        cmd.Parameters.AddWithValue("$desc", profile.Description.Trim());
        cmd.Parameters.AddWithValue("$color", string.IsNullOrWhiteSpace(profile.ColorHex) ? "#6366F1" : profile.ColorHex.Trim());
        cmd.Parameters.AddWithValue("$def", profile.IsDefault ? 1 : 0);
        cmd.Parameters.AddWithValue("$enabled", profile.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$sup", profile.SuppressNotifications ? 1 : 0);
        cmd.Parameters.AddWithValue("$layout", (int)profile.WindowLayoutPreset);
        cmd.Parameters.AddWithValue("$wifi", profile.AutoMatchWifiSsids ?? string.Empty);
        cmd.Parameters.AddWithValue("$procs", profile.AutoMatchProcessNames ?? string.Empty);
        cmd.Parameters.AddWithValue("$bat", profile.AutoMatchOnlyOnBattery ? 1 : 0);
        cmd.Parameters.AddWithValue("$mon", profile.AutoMatchRequiresExternalMonitor ? 1 : 0);
        cmd.Parameters.AddWithValue("$media", profile.AutoMatchCameraOrMicActive ? 1 : 0);
        cmd.Parameters.AddWithValue("$tStart", profile.AutoMatchTimeStart ?? string.Empty);
        cmd.Parameters.AddWithValue("$tEnd", profile.AutoMatchTimeEnd ?? string.Empty);
        cmd.Parameters.AddWithValue("$created", profile.CreatedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$updated", profile.UpdatedUtc.ToString("O"));

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM ContextProfiles WHERE Id = $id AND IsDefault = 0;";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static ContextProfile MapProfile(SqliteDataReader reader)
    {
        return new ContextProfile
        {
            Id = Guid.Parse(reader.GetString(0)),
            Name = reader.GetString(1),
            Description = reader.GetString(2),
            ColorHex = reader.GetString(3),
            IsDefault = reader.GetInt32(4) == 1,
            IsEnabled = reader.GetInt32(5) == 1,
            SuppressNotifications = reader.GetInt32(6) == 1,
            WindowLayoutPreset = (WindowLayoutPreset)reader.GetInt32(7),
            AutoMatchWifiSsids = reader.GetString(8),
            AutoMatchProcessNames = reader.GetString(9),
            AutoMatchOnlyOnBattery = reader.GetInt32(10) == 1,
            AutoMatchRequiresExternalMonitor = reader.GetInt32(11) == 1,
            AutoMatchCameraOrMicActive = reader.GetInt32(12) == 1,
            AutoMatchTimeStart = reader.GetString(13),
            AutoMatchTimeEnd = reader.GetString(14),
            CreatedUtc = DateTime.Parse(reader.GetString(15), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
            UpdatedUtc = DateTime.Parse(reader.GetString(16), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal)
        };
    }
}
