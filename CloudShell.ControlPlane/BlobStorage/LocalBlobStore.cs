using Microsoft.Data.Sqlite;

namespace CloudShell.BlobStorageService;

internal sealed record BlobInfo(string Name, long Length, string ContentType, string ETag, DateTimeOffset LastModified);

internal sealed class LocalBlobStore
{
    private readonly string connectionString;
    private readonly string files;
    private readonly Lock publication = new();

    public LocalBlobStore(string directory, string? filesDirectory)
    {
        files = filesDirectory ?? Path.Combine(directory, "objects");
        if (filesDirectory is null) Directory.CreateDirectory(files);
        if (!Directory.Exists(files) || new DirectoryInfo(files).LinkTarget is not null)
            throw new IOException("The assigned object directory is unavailable.");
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
        // Existing rows retain their inline bytes until the next successful replacement.
        command.CommandText = "SELECT count(*) FROM pragma_table_info('blobs') WHERE name = 'file_size'";
        if ((long)command.ExecuteScalar()! == 0)
        {
            command.CommandText = "ALTER TABLE blobs ADD COLUMN file_size INTEGER";
            command.ExecuteNonQuery();
        }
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
            SELECT name, coalesce(file_size, length(content)), media, etag, modified FROM blobs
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

    // Pin the file handle before a competing publication can retire this version.
    public (BlobInfo Info, Stream Content)? Read(string container, string name, Action<IDisposable> register)
    {
        lock (publication) return OpenVersion(container, name, register);
    }

    private (BlobInfo Info, Stream Content)? OpenVersion(string container, string name, Action<IDisposable> register)
    {
        var db = Open();
        register(db);
        using var command = db.CreateCommand();
        command.Transaction = db.BeginTransaction(deferred: true);
        register(command.Transaction);
        command.CommandText = """
            SELECT name, coalesce(file_size, length(content)), media, etag, modified, rowid, file_size FROM blobs
            WHERE container = $container AND name = $name
            """;
        command.Parameters.AddWithValue("$container", container);
        command.Parameters.AddWithValue("$name", name);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var info = ReadInfo(reader);
        if (reader.IsDBNull(6))
            return (info, new SqliteBlob(db, "blobs", "content", reader.GetInt64(5), readOnly: true));
        var path = VersionPath(info.ETag);
        if (new FileInfo(path).LinkTarget is not null) throw new IOException("Invalid object file.");
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length == info.Length) return (info, file);
        file.Dispose();
        throw new IOException("Incomplete object file.");
    }

    private string VersionPath(string etag)
    {
        if (etag.Length != 34 || !Guid.TryParseExact(etag.AsSpan(1, 32), "N", out var version))
            throw new InvalidDataException("Invalid object version.");
        return Path.Combine(files, $"{version:N}.blob");
    }

    // Only the local index makes a new, fully flushed file visible. Keys never become paths.
    public async Task<BlobInfo?> PutAsync(string container, string name, string media, Stream body,
        string? match, bool createOnly, int maxBytes, CancellationToken token)
    {
        var etag = $"\"{Guid.NewGuid():N}\"";
        var path = VersionPath(etag);
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var target = new FileStream(path, options);
        var published = false;
        try
        {
            long length = 0;
            await using (target)
            {
                var buffer = new byte[65536];
                int read;
                while ((read = await body.ReadAsync(buffer, token)) > 0)
                {
                    length += read;
                    if (length > maxBytes) throw new Microsoft.AspNetCore.Http.BadHttpRequestException("Object too large.", 413);
                    await target.WriteAsync(buffer.AsMemory(0, read), token);
                }
                target.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            var info = new BlobInfo(name, length, media, etag, DateTimeOffset.UtcNow);
            string? retired;
            lock (publication)
            {
                if (!Publish(container, info, match, createOnly, out retired)) return null;
                published = true;
            }
            if (retired is not null) Retire(retired);
            return info;
        }
        finally
        {
            if (!published) Retire(etag);
        }
    }

    private bool Publish(string container, BlobInfo info, string? match, bool createOnly, out string? retired)
    {
        retired = null;
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.Parameters.AddWithValue("$container", container);
        command.Parameters.AddWithValue("$name", info.Name);
        command.CommandText = "SELECT etag, file_size FROM blobs WHERE container = $container AND name = $name";
        using (var reader = command.ExecuteReader())
        {
            var current = reader.Read() ? reader.GetString(0) : null;
            if ((createOnly && current is not null) ||
                (match is not null && (current is null || match != "*" && match != current))) return false;
            if (current is not null && !reader.IsDBNull(1)) retired = current;
        }

        command.CommandText = """
            INSERT INTO blobs (container, name, media, etag, modified, content, file_size)
            VALUES ($container, $name, $media, $etag, $modified, zeroblob(0), $length)
            ON CONFLICT(container, name) DO UPDATE SET
                media = excluded.media, etag = excluded.etag, modified = excluded.modified,
                content = excluded.content, file_size = excluded.file_size
            """;
        command.Parameters.AddWithValue("$media", info.ContentType);
        command.Parameters.AddWithValue("$etag", info.ETag);
        command.Parameters.AddWithValue("$modified", info.LastModified.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$length", info.Length);
        command.ExecuteNonQuery();
        tx.Commit();
        return true;
    }

    public bool Delete(string container, string name, string? match)
    {
        string? retired;
        lock (publication)
        {
            using var db = Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                DELETE FROM blobs WHERE container = $container AND name = $name
                AND ($match IS NULL OR $match = '*' OR etag = $match)
                RETURNING etag, file_size
                """;
            command.Parameters.AddWithValue("$container", container);
            command.Parameters.AddWithValue("$name", name);
            command.Parameters.AddWithValue("$match", (object?)match ?? DBNull.Value);
            using var reader = command.ExecuteReader();
            if (!reader.Read()) return false;
            retired = reader.IsDBNull(1) ? null : reader.GetString(0);
        }
        if (retired is not null) Retire(retired);
        return true;
    }

    private void Retire(string etag)
    {
        // A cleanup failure must not undo a published replacement or deletion.
        try { File.Delete(VersionPath(etag)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
