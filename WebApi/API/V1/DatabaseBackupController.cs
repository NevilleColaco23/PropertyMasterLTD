using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PropertyMaster.Application.DatabaseBackups;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Application.UserActivity.Attributes;
using PropertyMaster.Infrastructure.Authentication.Core.Services;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// The database backup on the Admin Settings page. Master admin only, like that page, and the password is asked
    /// again because the file holds everything. The answer is always encrypted; the browser saves it or uploads it to
    /// the admin's Google Drive, so the API never holds any Google access. There is deliberately no restore here.
    /// </summary>
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/AdminSettings/Backup")]
    public class DatabaseBackupController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly ISystemAdminStore _admins;
        private readonly IUserService _users;
        private readonly IDatabaseBackup _backup;
        private readonly BackupSettings _settings;

        public DatabaseBackupController(IMediator mediator, ISystemAdminStore admins, IUserService users, IDatabaseBackup backup, BackupSettings settings)
            => (_mediator, _admins, _users, _backup, _settings) = (mediator, admins, users, backup, settings);

        private int UserId => this.ActingUserId(0);

        private async Task<bool> IsMasterAdmin(CancellationToken ct) =>
            !User.IsDemoGuest() && await _admins.IsSystemAdminAsync(UserId, ct);

        private ObjectResult Refuse(string message) => StatusCode(StatusCodes.Status403Forbidden, new { message });

        /// <summary>Whether backups are set up, and the Google client id the page needs for Google Drive (empty: no Drive).</summary>
        [HttpGet]
        public async Task<IActionResult> Status(CancellationToken ct)
        {
            if (!await IsMasterAdmin(ct)) return Refuse("Only the master admin can back up the database.");
            return Ok(new { configured = _backup.IsConfigured, googleClientId = _settings.GoogleClientId ?? "" });
        }

        public sealed record BackupBody(string? Password);

        /// <summary>Makes an encrypted backup of the whole database and returns the file.</summary>
        [HttpPost]
        [EnableRateLimiting(LoginRateLimit.PolicyName)]
        [LogExport("Database Backup", "Backed up the database", LogOnFailure = true)]
        public async Task<IActionResult> Create([FromBody] BackupBody body, CancellationToken ct)
        {
            if (!await IsMasterAdmin(ct)) return Refuse("Only the master admin can back up the database.");
            if (!_backup.IsConfigured)
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Backups are not set up yet: the backup key is missing or not valid." });
            if (string.IsNullOrEmpty(body?.Password)) return BadRequest(new { message = "Enter your password to make a backup." });

            var name = User.FindFirstValue(JwtRegisteredClaimNames.UniqueName) ?? "";
            if (!await _users.ConfirmPasswordAsync(UserId, name, body.Password)) return Refuse("The password was not accepted.");

            var file = await _mediator.Send(new CreateDatabaseBackupCommand(), ct);
            if (file == null) return Conflict(new { message = "Another backup is running. Try again in a moment." });

            Response.Headers.CacheControl = "no-store";
            return File(file.Content, "application/octet-stream", file.FileName);
        }
    }
}
