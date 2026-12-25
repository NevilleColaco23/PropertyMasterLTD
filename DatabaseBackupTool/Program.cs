using System.Security.Cryptography;
using System.Text;
using PropertyMaster.Application.DatabaseBackups;

const int MinPassphrase = 12;

try
{
    switch (args)
    {
        case ["new-key", var keyFile]: NewKey(keyFile); return 0;
        case ["decrypt", var keyFile, var backup, var output]: Decrypt(keyFile, backup, output); return 0;
        default:
            Console.Error.WriteLine("Usage:\n  DatabaseBackupTool new-key <new private key file>\n  DatabaseBackupTool decrypt <private key file> <backup.pmbackup> <output.archive.gz>");
            return 2;
    }
}
catch (Exception ex) when (ex is IOException or InvalidDataException or CryptographicException or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 1;
}

static void NewKey(string keyFile)
{
    if (File.Exists(keyFile)) throw new IOException($"{keyFile} already exists. It is never replaced: old backups need it.");
    var passphrase = ReadHidden($"Choose a passphrase for the private key (at least {MinPassphrase} characters): ");
    if (passphrase.Length < MinPassphrase) throw new ArgumentException($"The passphrase needs at least {MinPassphrase} characters.");
    if (ReadHidden("Type it again: ") != passphrase) throw new ArgumentException("The passphrases are not the same.");

    using var rsa = RSA.Create(4096);
    var pem = rsa.ExportEncryptedPkcs8PrivateKeyPem(passphrase, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000));
    using (var file = new StreamWriter(new FileStream(keyFile, FileMode.CreateNew))) file.Write(pem);

    Console.WriteLine($"\nPrivate key saved to {Path.GetFullPath(keyFile)}");
    Console.WriteLine("Keep a copy of the file AND the passphrase in a safe place. Without both, no backup can ever be opened.");
    Console.WriteLine("\nPublic key, for Backup:PublicKey in WebApi/appsettings.json (not a secret):\n");
    Console.WriteLine(Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()));
}

static void Decrypt(string keyFile, string backup, string output)
{
    using var rsa = RSA.Create();
    var pem = File.ReadAllText(keyFile);
    try { rsa.ImportFromEncryptedPem(pem, ReadHidden("Passphrase of the private key: ")); }
    catch (CryptographicException) { throw new CryptographicException("The passphrase is wrong, or this is not the private key file."); }

    using var input = File.OpenRead(backup);
    var created = false;
    try
    {
        using var plain = new FileStream(output, FileMode.CreateNew);
        created = true;
        BackupEncryption.Decrypt(input, plain, rsa);
    }
    catch
    {
        if (created) File.Delete(output); // never leave a half-decrypted file behind
        throw;
    }
    Console.WriteLine($"Decrypted to {Path.GetFullPath(output)}");
}

static string ReadHidden(string prompt)
{
    Console.Write(prompt);
    if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
    var text = new StringBuilder();
    for (var key = Console.ReadKey(true); key.Key != ConsoleKey.Enter; key = Console.ReadKey(true))
    {
        if (key.Key == ConsoleKey.Backspace) { if (text.Length > 0) text.Length--; }
        else if (!char.IsControl(key.KeyChar)) text.Append(key.KeyChar);
    }
    Console.WriteLine();
    return text.ToString();
}
