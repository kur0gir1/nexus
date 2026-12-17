using Microsoft.Data.Sqlite;

namespace Nexus.App.Services;

public sealed class LocalStore(string path)
{
    public static LocalStore Current { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nexus", "nexus.db"));
    private readonly SemaphoreSlim gate = new(1);
    private bool ready;

    private async Task<T> ExecuteAsync<T>(Func<SqliteConnection, T> action)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                using var connection = new SqliteConnection(new SqliteConnectionStringBuilder {
                    DataSource = path, DefaultTimeout = 3, Pooling = false
                }.ToString());
                connection.Open();
                if (!ready)
                {
                    using var command = connection.CreateCommand();
                    command.CommandText = "PRAGMA user_version";
                    var version = (long)command.ExecuteScalar()!;
                    if (version > 1) throw new InvalidDataException("Newer NEXUS data format.");
                    if (version == 0)
                    {
                        using var transaction = connection.BeginTransaction();
                        command.Transaction = transaction;
                        command.CommandText = """
                            CREATE TABLE IF NOT EXISTS settings(
                                key TEXT PRIMARY KEY, value TEXT NOT NULL, updated_at INTEGER NOT NULL);
                            PRAGMA user_version=1;
                            """;
                        command.ExecuteNonQuery();
                        transaction.Commit();
                    }
                    ready = true;
                }
                return action(connection);
            }).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public Task<string?> ReadAsync(string key) => ExecuteAsync(connection =>
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM settings WHERE key=$key";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    });

    public Task WriteAsync(string key, string value) => ExecuteAsync(connection =>
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO settings(key,value,updated_at) VALUES($key,$value,unixepoch())
            ON CONFLICT(key) DO UPDATE SET value=excluded.value, updated_at=excluded.updated_at;
            """;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        return command.ExecuteNonQuery();
    });
}
