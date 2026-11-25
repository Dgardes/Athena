using System.Text.Encodings.Web;
using System.Text.Json;
using Athena_Core.Core;
using Microsoft.Data.Sqlite;

namespace Athena_Core.Storage;

/// <summary>Local key-value storage: one table with JSON values.</summary>
public sealed class SqliteStorageProvider : IStorageProvider, IDisposable
{
    public const string InMemory = ":memory:";

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly SqliteConnection _connection;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public SqliteStorageProvider(string databasePath)
    {
        if (databasePath != InMemory && Path.GetDirectoryName(Path.GetFullPath(databasePath)) is { } directory)
            Directory.CreateDirectory(directory);

        var connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false };
        _connection = new SqliteConnection(connectionString.ToString());
        _connection.Open();

        using var command = _connection.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS kv (key TEXT PRIMARY KEY, value TEXT NOT NULL)";
        command.ExecuteNonQuery();
    }

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var values = await ReadAsync<T>("SELECT value FROM kv WHERE key = $key", key, ct);
        return values.Count > 0 ? values[0] : default;
    }

    public Task SetAsync<T>(string key, T value, CancellationToken ct = default) =>
        ExecuteAsync(
            "INSERT INTO kv (key, value) VALUES ($key, $value) ON CONFLICT(key) DO UPDATE SET value = $value",
            key, JsonSerializer.Serialize(value, Json), ct);

    public async Task<IReadOnlyList<T>> QueryAsync<T>(string keyPrefix, Func<T, bool>? predicate = null, CancellationToken ct = default)
    {
        var values = await ReadAsync<T>(
            "SELECT value FROM kv WHERE substr(key, 1, length($key)) = $key ORDER BY key", keyPrefix, ct);
        return predicate is null ? values : values.Where(predicate).ToList();
    }

    public Task DeleteAsync(string key, CancellationToken ct = default) =>
        ExecuteAsync("DELETE FROM kv WHERE key = $key", key, null, ct);

    public void Dispose()
    {
        _connection.Dispose();
        _gate.Dispose();
    }

    private async Task<List<T>> ReadAsync<T>(string sql, string key, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("$key", key);
            using var reader = await command.ExecuteReaderAsync(ct);

            var result = new List<T>();
            while (await reader.ReadAsync(ct))
                result.Add(JsonSerializer.Deserialize<T>(reader.GetString(0), Json)!);
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ExecuteAsync(string sql, string key, string? value, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("$key", key);
            if (value is not null)
                command.Parameters.AddWithValue("$value", value);
            await command.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }
}
