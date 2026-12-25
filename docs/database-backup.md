# Database backup

The **Back up now** button in Admin Settings makes one encrypted file with every collection of the database. Only a master
admin can use it, and it asks for their password again. The file is downloaded or uploaded to Google Drive.

The API only has the public key, which can lock a backup but not open it. **Without the private key file and its
passphrase, nobody can open a backup.**

## Set up the key (once)

1. From the repo root: `dotnet run --project DatabaseBackupTool -- new-key "<folder outside the repo>\propertymaster-backup-key.pem"`
2. Choose a passphrase. Keep a copy of the key file and the passphrase in a safe place, not next to the backups.
3. Put the public key it prints in `Backup:PublicKey` in `WebApi/appsettings.json` (it is not a secret), then deploy.

Without a valid key the button is not shown. After changing the key, keep the old private key for the older backups.

## Set up Google Drive (once, optional)

In [Google Cloud Console](https://console.cloud.google.com/), in one project:

1. Enable the **Google Drive API**.
2. Set up the OAuth consent screen with the scope `https://www.googleapis.com/auth/drive.file` (only files this app makes).
   While the app is in testing, add the Google accounts that will be used as test users.
3. Create an OAuth client id of type **Web application**. Authorised JavaScript origins: the live site's address and
   `http://localhost:4200`. No redirect URI and no client secret are needed.
4. Put the client id in `Backup:GoogleClientId` in `WebApi/appsettings.json`, then deploy.

The browser uploads the file itself, to the folder `PropertyMaster Backups` of the account picked in Google's window. The
API never gets access to the Drive. Old backups there are not deleted automatically.

## Restore

Restoring is only possible from a PC, into a separate test database (`ListingDB_restore_test`), never over the live one:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/mongo/db-backup/Restore-Database.ps1 -File "<backup>.pmbackup" -KeyFile "<key>.pem"
```

It needs the MongoDB Database Tools (see [scripts/mongo/db-backup](../scripts/mongo/db-backup/README.md)). Inside the
encryption the file is a normal gzip `mongodump` archive. To only decrypt it:
`dotnet run --project DatabaseBackupTool -- decrypt <key>.pem <backup>.pmbackup <output>.archive.gz`

## Good to know

- Records changed while a backup runs may be only partly in it, so make it at a quiet time.
- Time series collections are not supported: the backup fails instead of leaving them out.
- Every attempt is in the activity log (when activity logging is on), and one backup runs at a time.
