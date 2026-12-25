# Database backup

These scripts run on your PC. For the button on the Admin Settings page, see [docs/database-backup.md](../../../docs/database-backup.md).

Install the tools once: `winget install --id MongoDB.DatabaseTools -e`

| I want to | Command (from the repo root) | Changes data? |
|---|---|---|
| Back up everything to OneDrive | `powershell -ExecutionPolicy Bypass -File scripts/mongo/db-backup/Backup-Database.ps1` | No |
| Test a backup | `powershell -ExecutionPolicy Bypass -File scripts/mongo/db-backup/Restore-Database.ps1 -File "<backup file>"` | Only the `ListingDB_restore_test` database, which it replaces |

- Backups go to `PropertyMaster Backups` in OneDrive. The newest 30 are kept (`-Keep` changes that).
- The connection string comes from the WebApi user secrets (`ConnectionStrings:MongoDb`); it is never in these files.
- A backup holds personal data (guest documents, password hashes) and is not encrypted by the script. Don't share the
  folder or commit a backup.
- Records changed while a backup runs may be only partly in it, so run it at a quiet time.
