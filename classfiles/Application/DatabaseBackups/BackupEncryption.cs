using System.Buffers.Binary;
using System.Security.Cryptography;

namespace PropertyMaster.Application.DatabaseBackups;

/// <summary>
/// The encrypted backup file. A new random AES-256 key encrypts each file (AES-GCM, in chunks) and that key is itself
/// encrypted with the RSA public key, so the API can write backups but only the holder of the private key can open them.
/// Layout: "PMBAK001", key id (8 bytes), wrapped key length (int32) and wrapped key, then chunks of
/// length (int32, negative for the last one), ciphertext and tag. Everything is authenticated: a file that was
/// changed, reordered or cut short is refused.
/// </summary>
public static class BackupEncryption
{
    public const int MinKeyBits = 3072;
    private const int ChunkSize = 1024 * 1024;
    private const int TagSize = 16;
    private const int KeyIdSize = 8;
    private static readonly byte[] Magic = "PMBAK001"u8.ToArray();

    /// <summary>Reads the public key setting (base64 SubjectPublicKeyInfo). Throws CryptographicException or FormatException when it is not one.</summary>
    public static RSA ImportPublicKey(string base64)
    {
        var rsa = RSA.Create();
        try
        {
            rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(base64), out _);
            if (rsa.KeySize < MinKeyBits) throw new CryptographicException($"The backup key must have at least {MinKeyBits} bits.");
            return rsa;
        }
        catch
        {
            rsa.Dispose();
            throw;
        }
    }

    /// <summary>A stream that encrypts what is written to it. Call <see cref="EncryptingStream.Complete"/> at the end, or the file can't be opened.</summary>
    public static EncryptingStream Encrypt(Stream output, RSA publicKey) => new(output, publicKey);

    public static void Decrypt(Stream input, Stream output, RSA privateKey)
    {
        var header = new byte[Magic.Length + KeyIdSize + sizeof(int)];
        ReadExactly(input, header);
        if (!header.AsSpan(0, Magic.Length).SequenceEqual(Magic)) throw new InvalidDataException("This is not a PropertyMaster backup file.");
        if (!header.AsSpan(Magic.Length, KeyIdSize).SequenceEqual(KeyId(privateKey)))
            throw new CryptographicException("This backup was made with a different key.");

        var wrappedLength = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(Magic.Length + KeyIdSize));
        if (wrappedLength is <= 0 or > 4096) throw new InvalidDataException("The backup file is damaged.");
        var wrapped = new byte[wrappedLength];
        ReadExactly(input, wrapped);

        var key = privateKey.Decrypt(wrapped, RSAEncryptionPadding.OaepSHA256);
        try
        {
            using var aes = new AesGcm(key, TagSize);
            var headerHash = HeaderHash(header, wrapped);
            var length = new byte[sizeof(int)];
            var tag = new byte[TagSize];
            for (long index = 0; ; index++)
            {
                ReadExactly(input, length);
                var signed = BinaryPrimitives.ReadInt32LittleEndian(length);
                var last = signed < 0;
                var size = last ? ~signed : signed;
                if (size > ChunkSize) throw new InvalidDataException("The backup file is damaged.");

                var cipher = new byte[size];
                var plain = new byte[size];
                ReadExactly(input, cipher);
                ReadExactly(input, tag);
                aes.Decrypt(Nonce(index), cipher, tag, plain, AssociatedData(headerHash, last));
                output.Write(plain);
                if (!last) continue;
                if (input.ReadByte() != -1) throw new InvalidDataException("The backup file has extra data at the end.");
                return;
            }
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static byte[] KeyId(RSA key) => SHA256.HashData(key.ExportSubjectPublicKeyInfo())[..KeyIdSize];

    private static byte[] HeaderHash(byte[] header, byte[] wrapped) => SHA256.HashData([.. header, .. wrapped]);

    // Each file has its own key, so a counter never repeats a nonce
    private static byte[] Nonce(long index)
    {
        var nonce = new byte[12];
        BinaryPrimitives.WriteInt64LittleEndian(nonce, index);
        return nonce;
    }

    private static byte[] AssociatedData(byte[] headerHash, bool last) => [.. headerHash, last ? (byte)1 : (byte)0];

    private static void ReadExactly(Stream input, byte[] buffer)
    {
        try { input.ReadExactly(buffer); }
        catch (EndOfStreamException) { throw new InvalidDataException("The backup file is incomplete."); }
    }

    public sealed class EncryptingStream : Stream
    {
        private readonly Stream _output;
        private readonly AesGcm _aes;
        private readonly byte[] _headerHash;
        private readonly byte[] _buffer = new byte[ChunkSize];
        private int _used;
        private long _index;
        private bool _completed;

        internal EncryptingStream(Stream output, RSA publicKey)
        {
            _output = output;
            var key = RandomNumberGenerator.GetBytes(32);
            try
            {
                var wrapped = publicKey.Encrypt(key, RSAEncryptionPadding.OaepSHA256);
                var header = new byte[Magic.Length + KeyIdSize + sizeof(int)];
                Magic.CopyTo(header, 0);
                KeyId(publicKey).CopyTo(header, Magic.Length);
                BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(Magic.Length + KeyIdSize), wrapped.Length);
                output.Write(header);
                output.Write(wrapped);
                _headerHash = HeaderHash(header, wrapped);
                _aes = new AesGcm(key, TagSize);
            }
            finally { CryptographicOperations.ZeroMemory(key); }
        }

        public override void Write(ReadOnlySpan<byte> data)
        {
            if (_completed) throw new InvalidOperationException("The backup file is already complete.");
            while (data.Length > 0)
            {
                if (_used == ChunkSize) WriteChunk(last: false);
                var take = Math.Min(data.Length, ChunkSize - _used);
                data[..take].CopyTo(_buffer.AsSpan(_used));
                _used += take;
                data = data[take..];
            }
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        /// <summary>Writes the last chunk. Not done on Dispose, so a backup that failed half way never looks complete.</summary>
        public void Complete()
        {
            if (_completed) return;
            WriteChunk(last: true);
            _completed = true;
            _output.Flush();
        }

        private void WriteChunk(bool last)
        {
            var cipher = new byte[_used];
            var tag = new byte[TagSize];
            _aes.Encrypt(Nonce(_index++), _buffer.AsSpan(0, _used), cipher, tag, AssociatedData(_headerHash, last));
            var length = new byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(length, last ? ~_used : _used);
            _output.Write(length);
            _output.Write(cipher);
            _output.Write(tag);
            _used = 0;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _aes.Dispose();
                CryptographicOperations.ZeroMemory(_buffer);
            }
            base.Dispose(disposing);
        }

        public override void Flush() { }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
