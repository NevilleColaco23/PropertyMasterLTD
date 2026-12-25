using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;

namespace PropertyMaster.Application.DatabaseBackups;

/// <summary>
/// The "Backup" settings. Neither is a secret: the public key can only lock a backup, and a Google client id is public.
/// </summary>
public sealed record BackupSettings(string? PublicKey, string? GoogleClientId);

/// <summary>An encrypted backup, ready to send. Disposing the stream deletes the temporary file behind it.</summary>
public sealed record DatabaseBackupFile(Stream Content, string FileName);

public interface IDatabaseBackup
{
    /// <summary>Whether a usable public key is set. Without one no backup is made: it is never written unencrypted.</summary>
    bool IsConfigured { get; }

    /// <summary>Backs up every collection of the database. Null when another backup is still running.</summary>
    Task<DatabaseBackupFile?> CreateAsync(CancellationToken ct = default);
}

public sealed record CreateDatabaseBackupCommand : IRequest<DatabaseBackupFile?>;

public class CreateDatabaseBackupCommandHandler : IRequestHandler<CreateDatabaseBackupCommand, DatabaseBackupFile?>
{
    private readonly IDatabaseBackup _backup;

    public CreateDatabaseBackupCommandHandler(IDatabaseBackup backup) => _backup = backup;

    public Task<DatabaseBackupFile?> Handle(CreateDatabaseBackupCommand request, CancellationToken ct) => _backup.CreateAsync(ct);
}

public class MongoDatabaseBackup : IDatabaseBackup
{
    public const string FileExtension = ".pmbackup";
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    private readonly IMongoDatabase _db;
    private readonly BackupSettings _settings;

    public MongoDatabaseBackup(IMongoDatabase db, BackupSettings settings) => (_db, _settings) = (db, settings);

    public bool IsConfigured
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_settings.PublicKey)) return false;
            try
            {
                using var key = BackupEncryption.ImportPublicKey(_settings.PublicKey);
                return true;
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException) { return false; }
        }
    }

    public async Task<DatabaseBackupFile?> CreateAsync(CancellationToken ct = default)
    {
        using var key = BackupEncryption.ImportPublicKey(_settings.PublicKey ?? "");
        if (!await OneAtATime.WaitAsync(0, ct)) return null;

        FileStream? file = null;
        try
        {
            // Only encrypted data reaches the disk. A file, not memory, so that a large database doesn't exhaust the
            // server, and so that a backup that fails half way is an error and not a cut-off download.
            file = new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
            using (var encrypted = BackupEncryption.Encrypt(file, key))
            {
                using (var gzip = new GZipStream(encrypted, CompressionLevel.Optimal, leaveOpen: true))
                    await WriteArchiveAsync(gzip, ct);
                encrypted.Complete();
            }

            file.Position = 0;
            return new DatabaseBackupFile(file, $"{_db.DatabaseNamespace.DatabaseName}-{DateTime.UtcNow:yyyyMMdd-HHmmss}{FileExtension}");
        }
        catch
        {
            if (file != null) await file.DisposeAsync();
            throw;
        }
        finally { OneAtATime.Release(); }
    }

    private async Task WriteArchiveAsync(Stream output, CancellationToken ct)
    {
        var infos = (await (await _db.ListCollectionsAsync(cancellationToken: ct)).ToListAsync(ct))
            .Where(c => !c["name"].AsString.StartsWith("system.", StringComparison.Ordinal))
            .OrderBy(c => c["name"].AsString, StringComparer.Ordinal)
            .ToList();

        var collections = new List<ArchiveCollection>();
        foreach (var info in infos)
        {
            var name = info["name"].AsString;
            var type = info.GetValue("type", "collection").AsString;
            // A time series collection is stored differently. Fail rather than leave its data out unnoticed.
            if (type is not ("collection" or "view")) throw new NotSupportedException($"The backup does not support the {type} collection {name}.");
            collections.Add(new ArchiveCollection(name, type, await MetadataAsync(info, name, type, ct)));
        }
        if (collections.Count == 0) throw new InvalidOperationException("The database has no collections to back up.");

        var build = await _db.RunCommandAsync<BsonDocument>(new BsonDocument("buildInfo", 1), cancellationToken: ct);
        var archive = new MongoArchiveWriter(output, _db.DatabaseNamespace.DatabaseName);
        archive.WriteHeader(build["version"].AsString, collections);
        // A view has no documents of its own, but mongorestore stops when anything in the list has no entry here
        foreach (var c in collections)
            await archive.WriteCollectionAsync(c.Name, c.Type == "view" ? AsyncEnumerable.Empty<ReadOnlyMemory<byte>>() : DocumentsAsync(c.Name, ct));
    }

    private async Task<string> MetadataAsync(BsonDocument info, string name, string type, CancellationToken ct)
    {
        var indexes = new BsonArray();
        if (type == "collection")
            indexes.AddRange(await (await _db.GetCollection<BsonDocument>(name).Indexes.ListAsync(ct)).ToListAsync(ct));

        var metadata = new BsonDocument
        {
            { "options", info.GetValue("options", new BsonDocument()) },
            { "indexes", indexes },
            { "collectionName", name },
            { "type", type }
        };
        return metadata.ToJson(new JsonWriterSettings { OutputMode = JsonOutputMode.CanonicalExtendedJson });
    }

    // Raw documents: copied byte for byte, whatever the app's own classes know about them
    private async IAsyncEnumerable<ReadOnlyMemory<byte>> DocumentsAsync(string collection, [EnumeratorCancellation] CancellationToken ct)
    {
        using var cursor = await _db.GetCollection<RawBsonDocument>(collection)
            .Find(FilterDefinition<RawBsonDocument>.Empty).ToCursorAsync(ct);
        while (await cursor.MoveNextAsync(ct))
        {
            foreach (var document in cursor.Current)
            {
                using (document)
                {
                    var bytes = new byte[document.Slice.Length];
                    document.Slice.GetBytes(0, bytes, 0, bytes.Length);
                    yield return bytes;
                }
            }
        }
    }
}
