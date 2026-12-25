using System.Buffers.Binary;
using MongoDB.Bson;

namespace PropertyMaster.Application.DatabaseBackups;

/// <summary>One collection or view of a backup. Metadata is what mongorestore needs to recreate it: options and indexes.</summary>
public sealed record ArchiveCollection(string Name, string Type, string Metadata);

/// <summary>
/// Writes the archive format of mongodump (--archive), so a backup is restored with MongoDB's own mongorestore. First
/// the list of collections, then the documents of each collection, one collection after another.
/// </summary>
public sealed class MongoArchiveWriter
{
    private const uint Magic = 0x8199e26d;
    private const uint Terminator = 0xffffffff;
    private static readonly ulong[] CrcTable = BuildCrcTable();

    private readonly Stream _output;
    private readonly string _database;

    public MongoArchiveWriter(Stream output, string database) => (_output, _database) = (output, database);

    public void WriteHeader(string serverVersion, IEnumerable<ArchiveCollection> collections)
    {
        WriteUInt32(Magic);
        Write(new BsonDocument
        {
            { "concurrent_collections", 1 },
            { "version", "0.1" },
            { "server_version", serverVersion },
            { "tool_version", "PropertyMaster" }
        });
        foreach (var c in collections)
            Write(new BsonDocument
            {
                { "db", _database }, { "collection", c.Name }, { "metadata", c.Metadata }, { "size", 0 }, { "type", c.Type }
            });
        WriteUInt32(Terminator);
    }

    /// <summary>Writes a collection's documents (raw BSON) and returns how many there were.</summary>
    public async Task<long> WriteCollectionAsync(string collection, IAsyncEnumerable<ReadOnlyMemory<byte>> documents)
    {
        long count = 0;
        var crc = ulong.MaxValue;
        await foreach (var document in documents)
        {
            if (count++ == 0) Write(Namespace(collection, false, 0));
            _output.Write(document.Span);
            foreach (var b in document.Span) crc = CrcTable[(byte)crc ^ b] ^ (crc >> 8);
        }
        if (count > 0) WriteUInt32(Terminator);

        Write(Namespace(collection, true, unchecked((long)~crc)));
        WriteUInt32(Terminator);
        return count;
    }

    private BsonDocument Namespace(string collection, bool end, long crc) => new()
    {
        { "db", _database }, { "collection", collection }, { "EOF", end }, { "CRC", crc }
    };

    private void Write(BsonDocument document) => _output.Write(document.ToBson());

    private void WriteUInt32(uint value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        _output.Write(bytes);
    }

    // CRC-64 with the ECMA polynomial, which mongorestore checks for every collection
    private static ulong[] BuildCrcTable()
    {
        var table = new ulong[256];
        for (var i = 0; i < table.Length; i++)
        {
            var value = (ulong)i;
            for (var bit = 0; bit < 8; bit++) value = (value & 1) == 1 ? (value >> 1) ^ 0xC96C5795D7870F42 : value >> 1;
            table[i] = value;
        }
        return table;
    }
}
