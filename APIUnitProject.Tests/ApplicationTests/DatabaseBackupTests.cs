using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using PropertyMaster.Application.DatabaseBackups;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class BackupEncryptionTests
    {
        private static readonly RSA Key = RSA.Create(BackupEncryption.MinKeyBits);

        private static byte[] Encrypt(byte[] data, bool complete = true)
        {
            using var output = new MemoryStream();
            using (var stream = BackupEncryption.Encrypt(output, Key))
            {
                stream.Write(data, 0, data.Length);
                if (complete) stream.Complete();
            }
            return output.ToArray();
        }

        private static byte[] Decrypt(byte[] file, RSA? key = null)
        {
            using var output = new MemoryStream();
            BackupEncryption.Decrypt(new MemoryStream(file), output, key ?? Key);
            return output.ToArray();
        }

        [Theory]
        [InlineData(0)]
        [InlineData(10)]
        [InlineData(1024 * 1024)]          // exactly one chunk
        [InlineData(2 * 1024 * 1024 + 5)]  // several chunks
        public void RoundTrip(int size)
        {
            var data = RandomNumberGenerator.GetBytes(size);
            Assert.Equal(data, Decrypt(Encrypt(data)));
        }

        [Fact]
        public void File_DoesNotContainTheData_AndIsNeverTheSameTwice()
        {
            var data = Encoding.UTF8.GetBytes("guest@example.test");
            var file = Encrypt(data);
            Assert.Equal(-1, file.AsSpan().IndexOf(data));
            Assert.NotEqual(file, Encrypt(data));
        }

        [Fact]
        public void ChangedByte_IsRefused()
        {
            var file = Encrypt(new byte[100]);
            file[^20] ^= 1;
            Assert.ThrowsAny<CryptographicException>(() => Decrypt(file));
        }

        [Fact]
        public void IncompleteOrExtendedFile_IsRefused()
        {
            var data = new byte[1024 * 1024 + 5];
            Assert.Throws<InvalidDataException>(() => Decrypt(Encrypt(data, complete: false)));
            Assert.Throws<InvalidDataException>(() => Decrypt(Encrypt(data)[..^1]));
            Assert.Throws<InvalidDataException>(() => Decrypt([.. Encrypt(data), 0]));
        }

        [Fact]
        public void OtherKeyOrOtherFile_IsRefused()
        {
            using var other = RSA.Create(BackupEncryption.MinKeyBits);
            Assert.Contains("different key", Assert.Throws<CryptographicException>(() => Decrypt(Encrypt(new byte[1]), other)).Message);
            Assert.Throws<InvalidDataException>(() => Decrypt(new byte[100]));
        }

        [Fact]
        public void IsConfigured_OnlyWithAStrongPublicKey()
        {
            static bool Configured(string? key) => new MongoDatabaseBackup(null!, new BackupSettings(key, null)).IsConfigured;
            using var weak = RSA.Create(1024);

            Assert.True(Configured(Convert.ToBase64String(Key.ExportSubjectPublicKeyInfo())));
            Assert.False(Configured(null));
            Assert.False(Configured(""));
            Assert.False(Configured("not a key"));
            Assert.False(Configured(Convert.ToBase64String(new byte[50])));
            Assert.False(Configured(Convert.ToBase64String(weak.ExportSubjectPublicKeyInfo())));
        }
    }

    public class MongoArchiveWriterTests
    {
        private static async IAsyncEnumerable<ReadOnlyMemory<byte>> Documents(params BsonDocument[] documents)
        {
            foreach (var d in documents) { await Task.Yield(); yield return d.ToBson(); }
        }

        [Fact]
        public async Task WritesTheMongodumpLayout()
        {
            using var output = new MemoryStream();
            var writer = new MongoArchiveWriter(output, "Db");
            writer.WriteHeader("8.0.0", new[] { new ArchiveCollection("A", "collection", "{}") });
            Assert.Equal(2, await writer.WriteCollectionAsync("A", Documents(new BsonDocument("_id", 1), new BsonDocument("_id", 2))));

            // null stands for a terminator
            var parts = new List<BsonDocument?>();
            var bytes = output.ToArray();
            Assert.Equal(0x8199e26d, BinaryPrimitives.ReadUInt32LittleEndian(bytes));
            for (var at = 4; at < bytes.Length;)
            {
                var length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at));
                parts.Add(length == -1 ? null : BsonSerializer.Deserialize<BsonDocument>(bytes[at..(at + length)]));
                at += length == -1 ? 4 : length;
            }

            Assert.Equal(new[] { false, false, true, false, false, false, true, false, true }, parts.Select(p => p == null));
            Assert.Equal("A", parts[1]!["collection"]);
            Assert.False(parts[3]!["EOF"].AsBoolean);
            Assert.True(parts[7]!["EOF"].AsBoolean);
        }

        [Fact]
        public async Task Checksum_IsCrc64Ecma()
        {
            // The published check value of CRC-64/XZ for "123456789"
            using var output = new MemoryStream();
            async IAsyncEnumerable<ReadOnlyMemory<byte>> Check() { await Task.Yield(); yield return "123456789"u8.ToArray(); }
            await new MongoArchiveWriter(output, "Db").WriteCollectionAsync("A", Check());

            var bytes = output.ToArray();
            var end = BsonSerializer.Deserialize<BsonDocument>(bytes[(BinaryPrimitives.ReadInt32LittleEndian(bytes) + 9 + 4)..^4]);
            Assert.Equal(0x995DC9BBDF1939FA, unchecked((ulong)end["CRC"].AsInt64));
        }
    }
}
