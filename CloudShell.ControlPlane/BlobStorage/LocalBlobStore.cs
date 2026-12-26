using Microsoft.Data.Sqlite;

namespace CloudShell.BlobStorageService;

internal sealed record BlobInfo(string Name, long Length, string ContentType, string ETag, DateTimeOffset LastModified);

internal sealed class LocalBlobStore
{
    private readonly string connectionString;

    public string TemporaryDirectory { get; }

    public LocalBlobStore(string directory, string? temporaryDirectory)
    {
        TemporaryDirectory = temporaryDirectory ?? Path.GetTempPath();
        Directory.CreateDirectory(directory);
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "blobs.db"),
            Pooling = false
        }.ToString();
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS blobs (
                container TEXT NOT NULL, name TEXT NOT NULL, media TEXT NOT NULL,
                etag TEXT NOT NULL, modified INTEGER NOT NULL, content BLOB NOT NULL,
                UNIQUE(container, name)
            );
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(connectionString);
        db.Open();
        return db;
    }

    public IReadOnlyList<BlobInfo> List(string container, string prefix, string after, int limit)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT name, length(content), media, etag, modified FROM blobs
            WHERE container = $container AND name > $after AND name >= $prefix
              AND instr(name, $prefix) = 1
            ORDER BY name LIMIT $limit
            """;
        command.Parameters.AddWithValue("$container", container);
        command.Parameters.AddWithValue("$prefix", prefix);
        command.Parameters.AddWithValue("$after", after);
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var page = new List<BlobInfo>();
        while (reader.Read()) page.Add(ReadInfo(reader));
        return page;
    }

    private static BlobInfo ReadInfo(SqliteDataReader reader) =>
        new(reader.GetString(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3),
            DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4)));

    // Keep metadata and bytes on the same read snapshot even during a replacement.
    public (BlobInfo Info, Stream Content)? Read(string container, string name, Action<IDisposable> register)
    {
        var db = Open();
        register(db);
        using var command = db.CreateCommand();
        command.Transaction = db.BeginTransaction(deferred: true);
        register(command.Transaction);
        command.CommandText = """
            SELECT name, length(content), media, etag, modified, rowid FROM blobs
            WHERE container = $container AND name = $name
            """;
        command.Parameters.AddWithValue("$container", container);
        command.Parameters.AddWithValue("$name", name);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        return (ReadInfo(reader), new SqliteBlob(db, "blobs", "content", reader.GetInt64(5), readOnly: true));
    }

    // Only acquire the writer lock after receiving the complete request body.
    public BlobInfo? Put(string container, string name, string media, Stream body,
        string? match, bool createOnly, CancellationToken token)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.Parameters.AddWithValue("$container", container);
        command.Parameters.AddWithValue("$name", name);
        command.CommandText = "SELECT etag FROM blobs WHERE container = $container AND name = $name";
        var current = command.ExecuteScalar() as string;
        if ((createOnly && current is not null) || (match is not null && (current is null || match != "*" && match != current))) return null;

        var info = new BlobInfo(name, body.Length, media, $"\"{Guid.NewGuid():N}\"", DateTimeOffset.UtcNow);
        command.CommandText = """
            INSERT INTO blobs (container, name, media, etag, modified, content)
            VALUES ($container, $name, $media, $etag, $modified, zeroblob($length))
            ON CONFLICT(container, name) DO UPDATE SET
                media = excluded.media, etag = excluded.etag, modified = excluded.modified, content = excluded.content
            RETURNING rowid
            """;
        command.Parameters.AddWithValue("$media", info.ContentType);
        command.Parameters.AddWithValue("$etag", info.ETag);
        command.Parameters.AddWithValue("$modified", info.LastModified.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$length", info.Length);
        var row = (long)command.ExecuteScalar()!;
        using (var target = new SqliteBlob(db, "blobs", "content", row))
        {
            body.Position = 0;
            body.CopyTo(target);
        }
        token.ThrowIfCancellationRequested();
        tx.Commit();
        return info;
    }

    public bool Delete(string container, string name, string? match)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            DELETE FROM blobs WHERE container = $container AND name = $name
            AND ($match IS NULL OR $match = '*' OR etag = $match)
            """;
        command.Parameters.AddWithValue("$container", container);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$match", (object?)match ?? DBNull.Value);
        return command.ExecuteNonQuery() == 1;
    }
}
