using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using Microsoft.Data.Sqlite;

namespace ChronoRule.Core.Persistence;

public sealed class CategoryRepository : ICategoryRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public CategoryRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<List<Category>> GetAllAsync(CancellationToken ct = default)
    {
        var list = new List<Category>();
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, Name, ColorHex, IsDefault, SortOrder FROM Categories ORDER BY SortOrder ASC, Name ASC;";

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(MapCategory(reader));
        }
        return list;
    }

    public async Task<Category?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, Name, ColorHex, IsDefault, SortOrder FROM Categories WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? MapCategory(reader) : null;
    }

    public async Task<Category?> GetByNameAsync(string name, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, Name, ColorHex, IsDefault, SortOrder FROM Categories WHERE LOWER(Name) = LOWER($name) LIMIT 1;";
        cmd.Parameters.AddWithValue("$name", name.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? MapCategory(reader) : null;
    }

    public async Task<long> CreateAsync(Category category, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Categories (Name, ColorHex, IsDefault, SortOrder)
            VALUES ($name, $color, $isDefault, $sortOrder);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$name", category.Name.Trim());
        cmd.Parameters.AddWithValue("$color", category.ColorHex);
        cmd.Parameters.AddWithValue("$isDefault", category.IsDefault ? 1 : 0);
        cmd.Parameters.AddWithValue("$sortOrder", category.SortOrder);

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        category.Id = id;
        return id;
    }

    public async Task UpdateAsync(Category category, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Categories
            SET Name = $name, ColorHex = $color, SortOrder = $sortOrder
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", category.Id);
        cmd.Parameters.AddWithValue("$name", category.Name.Trim());
        cmd.Parameters.AddWithValue("$color", category.ColorHex);
        cmd.Parameters.AddWithValue("$sortOrder", category.SortOrder);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteAsync(long id, long fallbackCategoryId, CancellationToken ct = default)
    {
        if (id == fallbackCategoryId)
        {
            throw new InvalidOperationException("No se puede eliminar la categoría predeterminada.");
        }

        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

        await using (var reassignCmd = conn.CreateCommand())
        {
            reassignCmd.Transaction = tx;
            reassignCmd.CommandText = "UPDATE DetectedApplications SET CategoryId = $fallback WHERE CategoryId = $id;";
            reassignCmd.Parameters.AddWithValue("$fallback", fallbackCategoryId);
            reassignCmd.Parameters.AddWithValue("$id", id);
            await reassignCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using (var deleteCmd = conn.CreateCommand())
        {
            deleteCmd.Transaction = tx;
            deleteCmd.CommandText = "DELETE FROM Categories WHERE Id = $id AND IsDefault = 0;";
            deleteCmd.Parameters.AddWithValue("$id", id);
            await deleteCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    private static Category MapCategory(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        Name = reader.GetString(1),
        ColorHex = reader.GetString(2),
        IsDefault = reader.GetInt32(3) == 1,
        SortOrder = reader.GetInt32(4)
    };
}
