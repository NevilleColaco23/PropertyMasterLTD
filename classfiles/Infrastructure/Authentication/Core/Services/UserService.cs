using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Application.Users.CreateUser;
using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.TwoFactor;
using PropertyMaster.Infrastructure.Models;
using PropertyMaster.Infrastructure.Services;

namespace PropertyMaster.Infrastructure.Authentication.Core.Services;

public class UserService : IUserService
{
    private readonly UserManager<ApplicationUserIdentity> _userManager;
    private readonly SignInManager<ApplicationUserIdentity> _signInManager;
    private readonly ITokenService _tokenService;
    private readonly IMediator _mediator;
    private readonly ILogger<UserService> _logger;
    private readonly IEmailQueueService _emailQueueService;
    private readonly IMongoDatabase _mongoDatabase;
    private readonly IDemoPropertyService _demoPropertyService;
    private readonly IConfiguration _configuration;
    private readonly ITwoFactorService _twoFactor;
    private readonly PropertyMaster.Application.AdminSettings.IAppSettings? _settings;

    public UserService(
        UserManager<ApplicationUserIdentity> userManager, 
        SignInManager<ApplicationUserIdentity> signInManager, 
        ITokenService tokenService, 
        IMediator mediator, 
        ILogger<UserService> logger, 
        IEmailQueueService emailQueueService,
        IMongoDatabase mongoDatabase,
        IDemoPropertyService demoPropertyService,
        IConfiguration configuration,
        ITwoFactorService twoFactor,
        PropertyMaster.Application.AdminSettings.IAppSettings? settings = null)
    {
        _settings = settings;
        _twoFactor = twoFactor;
        _userManager = userManager;
        _signInManager = signInManager;
        _tokenService = tokenService;
        _mediator = mediator;
        _logger = logger;
        _emailQueueService = emailQueueService;
        _mongoDatabase = mongoDatabase;
        _demoPropertyService = demoPropertyService;
        _configuration = configuration;
    }

    // At most this many activation emails (sign-up + resends) go to one address per hour.
    private const int MaxActivationEmailsPerWindow = 3;
    private static readonly TimeSpan ActivationEmailWindow = TimeSpan.FromHours(1);

    // FrontendSettings:BaseUrl is set by Azure (app setting FrontendSettings__BaseUrl) and by
    // appsettings.Development.json. The local default only applies when it is missing.
    private string FrontendBaseUrl =>
        (_configuration["FrontendSettings:BaseUrl"]?.Trim('/') is { Length: > 0 } url
            ? url
            : "http://localhost:4200");

    public async Task<(MySignInResult result, SignInData? data)> SignIn(string username, string password)
    {
        var (result, user) = await CheckPasswordOfAsync(username, password);
        if (result != MySignInResult.Success || user == null) return (result, null);

        // The one place where a correct password becomes a token
        if (await _twoFactor.IsEnabledAsync(user.Id))
        {
            _logger.LogInformation("Password of user {UserId} accepted; a two-step code is needed", user.Id);
            return (MySignInResult.TwoFactorRequired, new SignInData { UserId = user.Id.ToString(), TwoFactorTicket = _twoFactor.CreateTicket(user) });
        }

        _logger.LogInformation("Sign-in successful for user {UserId}", user.Id);
        return (MySignInResult.Success, CreateSignInData(user));
    }

    public async Task<(MySignInResult result, SignInData? data)> SignInWithCodeAsync(string? ticket, string? code)
    {
        if (_twoFactor.ReadTicket(ticket) is not { } passed) return (MySignInResult.TwoFactorExpired, null);

        // Everything is checked again: the account can have changed since the password was accepted
        var user = await _userManager.FindByIdAsync(passed.UserId.ToString());
        if (user == null || (user.SecurityStamp ?? "") != passed.Stamp) return (MySignInResult.TwoFactorExpired, null);
        if (!user.EmailConfirmed) return (MySignInResult.NotAllowed, null);
        if (user.LockoutEnd > DateTimeOffset.UtcNow) return (MySignInResult.LockedOut, null); // or deactivated

        var check = await _twoFactor.CheckAsync(user, code, passed.Id);
        if (check == TwoFactorCheck.Accepted)
        {
            _logger.LogInformation("Sign-in with a two-step code successful for user {UserId}", user.Id);
            return (MySignInResult.Success, CreateSignInData(user));
        }
        return (check switch
        {
            TwoFactorCheck.LockedOut => MySignInResult.LockedOut,
            TwoFactorCheck.AppCodesUnavailable => MySignInResult.TwoFactorAppCodesUnavailable,
            TwoFactorCheck.StartAgain => MySignInResult.TwoFactorExpired,
            _ => MySignInResult.TwoFactorWrongCode
        }, null);
    }

    public async Task<(MySignInResult result, int? userId)> CheckPasswordAsync(string username, string password)
    {
        var (result, user) = await CheckPasswordOfAsync(username, password);
        return (result, result == MySignInResult.Success ? user?.Id : null);
    }

    /// <summary>Whether the password is right and the account may be used. Makes no token and doesn't look at a two-step code.</summary>
    private async Task<(MySignInResult result, ApplicationUserIdentity? user)> CheckPasswordOfAsync(string username, string password)
    {
        try
        {
            _logger.LogInformation("Password check for user: {Username}", username);

            // ⭐ HYBRID: Try Identity first
            var user = await _userManager.FindByEmailAsync(username);

            // ⭐ FALLBACK: If Identity can't find user, check MongoDB directly (for old users)
            if (user == null)
            {
                _logger.LogWarning("User not found via Identity, checking MongoDB directly for legacy users...");
                (user, var legacyUsers) = await FindLegacyUserAsync(username);

                if (user != null && legacyUsers != null)
                {
                    if (IsRefusedGuest(user)) return (MySignInResult.Failed, null);

                    _logger.LogInformation("Legacy user found: UserId={UserId}. Consider migrating to Identity.", user.Id);

                    // The same lock-out as Identity's: too many wrong passwords, or deactivated in User Account Master.
                    // LockoutEnabled is not asked for, because old documents may not have it
                    if (user.LockoutEnd > DateTimeOffset.UtcNow)
                    {
                        _logger.LogWarning("Sign-in failed: Account locked for legacy user {UserId}", user.Id);
                        return (MySignInResult.LockedOut, null);
                    }

                    // Verify password manually for legacy users
                    var passwordHasher = new PasswordHasher<ApplicationUserIdentity>();
                    var verificationResult = passwordHasher.VerifyHashedPassword(user, user.PasswordHash ?? "", password); // none: no password was ever set

                    if (verificationResult == PasswordVerificationResult.Failed)
                    {
                        _logger.LogWarning("Sign-in failed: Invalid password for legacy user {UserId}", user.Id);
                        var nowLocked = await CountFailureAsync(legacyUsers, user.Id);
                        return (nowLocked ? MySignInResult.LockedOut : MySignInResult.Failed, null);
                    }

                    // With two-step login on, only the code clears the count: see below
                    if (user.AccessFailedCount > 0 && !await _twoFactor.IsEnabledAsync(user.Id))
                    {
                        await legacyUsers.UpdateOneAsync(u => u.Id == user.Id,
                            Builders<ApplicationUserIdentity>.Update.Set(u => u.AccessFailedCount, 0));
                    }

                    // Check email confirmed for legacy users
                    if (!user.EmailConfirmed)
                    {
                        _logger.LogWarning("Sign-in failed: Email not confirmed for legacy user {UserId}", user.Id);
                        return (MySignInResult.NotAllowed, null);
                    }

                    return (MySignInResult.Success, user);
                }
            }

            if (user == null)
            {
                _logger.LogWarning("Sign-in failed: User not found for email {Username}", username);
                return (MySignInResult.Failed, null);
            }

            if (IsRefusedGuest(user)) return (MySignInResult.Failed, null);

            _logger.LogInformation("User found via Identity: UserId={UserId}, UserName={UserName}", user.Id, user.UserName);

            // Identity's own check clears the failed count for a right password. With two-step login on that would give
            // someone who knows the password as many tries of the code as they like, so here only the code clears it
            if (await _twoFactor.IsEnabledAsync(user.Id))
            {
                if (!user.EmailConfirmed) return (MySignInResult.NotAllowed, null);
                if (user.LockoutEnd > DateTimeOffset.UtcNow) return (MySignInResult.LockedOut, null);
                if (await _userManager.CheckPasswordAsync(user, password)) return (MySignInResult.Success, user);

                _logger.LogWarning("Sign-in failed: Invalid credentials for user {UserId}", user.Id);
                var locked = await CountFailureAsync(_mongoDatabase.GetCollection<ApplicationUserIdentity>("Users"), user.Id);
                return (locked ? MySignInResult.LockedOut : MySignInResult.Failed, null);
            }

            // ⭐ HYBRID: Use Identity's SignInManager (handles lockouts, email confirmation, password verification automatically)
            var result = await _signInManager.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);

            if (!result.Succeeded)
            {
                if (result.IsLockedOut)
                {
                    _logger.LogWarning("Sign-in failed: Account locked for user {UserId}", user.Id);
                    return (MySignInResult.LockedOut, null);
                }
                if (result.IsNotAllowed)
                {
                    _logger.LogWarning("Sign-in failed: Sign-in not allowed (email not confirmed?) for user {UserId}", user.Id);
                    return (MySignInResult.NotAllowed, null);
                }

                _logger.LogWarning("Sign-in failed: Invalid credentials for user {UserId}", user.Id);
                return (MySignInResult.Failed, null);
            }

            return (MySignInResult.Success, user);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred during the sign-in process for username: {Username}.", username);
            throw new Exception("An error occurred while signing in.", ex);
        }
    }

    /// <summary>
    /// The demo guest account never signs in with a password, only through <see cref="SignInGuestAsync"/>. It gets the
    /// answer of a wrong password, before the password is looked at, so failed attempts can't lock the shared account.
    /// </summary>
    private bool IsRefusedGuest(ApplicationUserIdentity user)
    {
        if (!IsGuest(user)) return false;

        _logger.LogWarning("Sign-in refused: the demo guest can't sign in with a password");
        return true;
    }

    public async Task<(MySignInResult result, SignInData? data)> SignInGuestAsync(string email)
    {
        var user = await _userManager.FindByEmailAsync(email);
        if (user == null || !IsGuest(user)
            || (_settings != null && !await _settings.IsEnabledAsync(PropertyMaster.Application.AdminSettings.AppSettingKeys.GuestLoginEnabled)))
            return (MySignInResult.Failed, null);

        if (user.LockoutEnd > DateTimeOffset.UtcNow + UserAccountHandlers.DeactivatedAfter)
        {
            _logger.LogWarning("Guest sign-in refused: the account is deactivated");
            return (MySignInResult.LockedOut, null);
        }
        if (user.LockoutEnd > DateTimeOffset.UtcNow)
        {
            // Left over from earlier wrong passwords. Cleared, because a locked account's session can't be refreshed
            await _mongoDatabase.GetCollection<ApplicationUserIdentity>("Users").UpdateOneAsync(u => u.Id == user.Id,
                Builders<ApplicationUserIdentity>.Update.Set(u => u.LockoutEnd, null).Set(u => u.AccessFailedCount, 0));
        }

        return (MySignInResult.Success, CreateSignInData(user));
    }

    private bool IsGuest(ApplicationUserIdentity user)
    {
        var guestEmail = _configuration["GuestSettings:Username"];
        return !string.IsNullOrWhiteSpace(guestEmail) &&
               string.Equals(user.Email, guestEmail, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Counts a wrong password for a legacy user, or one with two-step login, with Identity's limits (Identity/Startup.cs); true when that locked the
    /// account. Written straight to the document: Identity's own AccessFailedAsync refuses users without a security
    /// stamp. The count is raised in the database, so attempts made at the same moment are all counted.
    /// </summary>
    private async Task<bool> CountFailureAsync(IMongoCollection<ApplicationUserIdentity> users, int userId)
    {
        var limits = _userManager.Options.Lockout;
        var update = Builders<ApplicationUserIdentity>.Update;

        var updated = await users.FindOneAndUpdateAsync<ApplicationUserIdentity>(u => u.Id == userId,
            update.Inc(u => u.AccessFailedCount, 1),
            new FindOneAndUpdateOptions<ApplicationUserIdentity> { ReturnDocument = ReturnDocument.After });
        if (updated == null || updated.AccessFailedCount < limits.MaxFailedAccessAttempts) return false;

        await users.UpdateOneAsync(u => u.Id == userId, update
            .Set(u => u.LockoutEnabled, true)
            .Set(u => u.LockoutEnd, DateTimeOffset.UtcNow.Add(limits.DefaultLockoutTimeSpan))
            .Set(u => u.AccessFailedCount, 0));
        _logger.LogWarning("User {UserId} is locked after {Count} wrong passwords", userId, updated.AccessFailedCount);
        return true;
    }

    public async Task<bool> ConfirmPasswordAsync(int userId, string username, string password)
    {
        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password)) return false;

        // The same check as a sign-in (Identity users and legacy users, lock-out after repeated failures). The
        // password must also belong to the user who is asking: a token's name could name someone else's account.
        return await CheckPasswordAsync(username, password) == (MySignInResult.Success, userId);
    }

    public async Task<SignInData?> RefreshSignInAsync(int userId)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user == null || !user.EmailConfirmed || await _userManager.IsLockedOutAsync(user))
        {
            return null;
        }

        return CreateSignInData(user);
    }

    /// <summary>Our own JWT (not Identity cookies) and the user data that goes with it.</summary>
    private SignInData CreateSignInData(ApplicationUserIdentity user)
    {
        var customClaims = IsGuest(user)
            ? new[] { ("role", "Guest") }
            : (IEnumerable<(string, string)>)Array.Empty<(string, string)>();

        return new SignInData()
        {
            Username = user.UserName,
            Email = user.Email,
            Token = _tokenService.CreateAuthenticationToken(user.Id.ToString(), user.Email ?? user.UserName ?? "", customClaims),
            UserId = user.Id.ToString(),
            SecurityStamp = user.SecurityStamp,
            PropertyAccessList = user.PropertyAccessList?.Where(p => p.IsActive).Select(p => p.Id).ToList(),
        };
    }

    public async Task<(SignUpResult result, SignUpResultData? data)> SignUp(string username, string email, string password, string phoneNumber, string? propertyCode = null)
    {
        try
        {
            _logger.LogInformation("Sign-up attempt for email: {Email}", email);

            // ⭐ HYBRID: Use Identity's UserManager to check existing user
            var existingUser = await _userManager.FindByEmailAsync(email);
            if (existingUser != null)
            {
                // Sign-up is anonymous, so saying "this email already exists" would tell anyone who is registered.
                // Answer exactly as for a new account and tell the real owner by email instead.
                _logger.LogWarning("Sign-up with already-registered email {Email} (user {UserId}); answering as a normal sign-up",
                    email, existingUser.Id);

                // A new sign-up hashes the password; do the same so the response time doesn't give it away.
                _userManager.PasswordHasher.HashPassword(existingUser, password);

                await NotifyExistingAccountAsync(existingUser, email);

                var (resolved, notFound) = await ApplyPropertyCodesAsync(propertyCode, requestForUserId: null);
                return (SignUpResult.Success, new SignUpResultData
                {
                    Email = email,
                    LinkedProperties = resolved,
                    UnknownPropertyCodes = notFound,
                });
            }

            // ⭐ HYBRID: Create user with Identity (it will hash password and store in MongoDB)
            var user = new ApplicationUserIdentity
            {
                UserName = username,
                Email = email,
                PhoneNumber = phoneNumber,
                EmailConfirmed = false,
                PropertyAccessList = new List<PropertyAccess>()
            };

            var createResult = await _userManager.CreateAsync(user, password);

            if (!createResult.Succeeded)
            {
                var errors = string.Join(", ", createResult.Errors.Select(e => e.Description));
                _logger.LogError("Sign-up failed: {Errors}", errors);
                return (SignUpResult.Failed, null);
            }

            _logger.LogInformation("User created successfully: UserId={UserId}, Email={Email}", user.Id, user.Email);

            // ⭐ Generate email confirmation token using Identity
            var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);

            // Make token URL-safe
            var urlSafeToken = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(token))
                .Replace("+", "-")
                .Replace("/", "_")
                .Replace("=", "");

            _logger.LogInformation("Generated activation token for user {UserId} with length {TokenLength}", user.Id, urlSafeToken.Length);

            // Queue activation email
            try
            {
                var activationLink = $"{FrontendBaseUrl}/activate?userId={user.Id}&token={urlSafeToken}";
                var htmlBody = ActivationEmail.BuildHtml(username, activationLink, isResend: false);

                await _emailQueueService.QueueEmailAsync(email, ActivationEmail.Subject, htmlBody, "activation");
                _logger.LogInformation("Activation email queued for user {UserId}", user.Id);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to queue activation email for user {UserId}", user.Id);
                // Don't fail signup if email fails
            }

            var (linkedProperties, unknownPropertyCodes) = await ApplyPropertyCodesAsync(propertyCode, user.Id);

            return (
                SignUpResult.Success,
                data: new SignUpResultData()
                {
                    UserId = user.Id,
                    Email = user.Email,
                    LinkedProperties = linkedProperties,
                    UnknownPropertyCodes = unknownPropertyCodes,
                }
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during sign-up for email: {Email}", email);
            return (SignUpResult.Failed, null);
        }
    }

    /// <summary>At most this many property codes in one sign-up.</summary>
    public const int MaxPropertyCodes = 5;

    /// <summary>The property codes typed at sign-up (comma-separated), each once.</summary>
    public static List<string> ParsePropertyCodes(string? propertyCode) =>
        (propertyCode ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// Works through the comma-separated property codes typed at sign-up. With <paramref name="requestForUserId"/> each
    /// property found is added to the user's list switched off, until a system admin approves it in User Account
    /// Master; without it (sign-up with an address that already has an account) the codes are only looked up, so the
    /// answer looks the same either way.
    /// Blank = no property (the user sees an empty property selector). What happened to each code is returned, so
    /// the sign-up screen can say so instead of failing silently.
    /// </summary>
    private async Task<(List<string> linked, List<string> unknown)> ApplyPropertyCodesAsync(string? propertyCode, int? requestForUserId)
    {
        var linked = new List<string>();
        var unknown = new List<string>();
        try
        {
            if (string.IsNullOrWhiteSpace(propertyCode))
            {
                _logger.LogInformation("No property code provided for user {UserId} — PropertyAccessList will be empty.", requestForUserId);
                return (linked, unknown);
            }

            // The API refuses more than this before it gets here
            var codes = ParsePropertyCodes(propertyCode).Take(MaxPropertyCodes).ToList();

            _logger.LogInformation("Processing {Count} property code(s) for user {UserId}: {Codes}",
                codes.Count, requestForUserId, string.Join(", ", codes));

            foreach (var code in codes)
            {
                var validPropertyId = await _demoPropertyService.ValidateAndGetPropertyIdAsync(code);
                if (!validPropertyId.HasValue)
                {
                    _logger.LogWarning("Property code '{Code}' not found or inactive — skipping for user {UserId}", code, requestForUserId);
                    unknown.Add(code);
                    continue;
                }

                if (requestForUserId is { } userId)
                {
                    if (!await _demoPropertyService.RequestUserAccessToPropertyAsync(userId, validPropertyId.Value))
                    {
                        unknown.Add(code);
                        continue;
                    }
                    _logger.LogInformation("Property access of user {UserId} for code '{Code}' (ID: {PropertyId}) waits for approval",
                        userId, code, validPropertyId.Value);
                }

                linked.Add(await PropertyNameAsync(validPropertyId.Value) ?? code);
            }
        }
        catch (Exception propertyEx)
        {
            _logger.LogError(propertyEx, "Error adding property access for user {UserId}", requestForUserId);
            // Don't fail signup if property access fails
        }
        return (linked, unknown);
    }

    /// <summary>
    /// Someone signed up with an address that already has an account. Tell the owner by email instead of telling
    /// whoever filled in the form: a fresh activation link if the account was never activated, otherwise a note
    /// that the account exists. Both are limited per address, and failures never change the sign-up answer.
    /// </summary>
    private async Task NotifyExistingAccountAsync(ApplicationUserIdentity user, string typedEmail)
    {
        try
        {
            var to = string.IsNullOrWhiteSpace(user.Email) ? typedEmail : user.Email;

            if (!user.EmailConfirmed)
            {
                // Same path as "resend activation", including its per-address limit.
                var (_, message) = await ResendActivationEmail(to);
                _logger.LogInformation("Sign-up with unactivated address {Email}: {Outcome}", to, message);
                return;
            }

            var recent = await _emailQueueService.CountRecentAsync(to, AccountExistsEmail.Type, ActivationEmailWindow);
            if (recent >= MaxActivationEmailsPerWindow)
            {
                _logger.LogWarning("Account-exists email to {Email} skipped: {Count} sent in the last hour", to, recent);
                return;
            }

            await _emailQueueService.QueueEmailAsync(to, AccountExistsEmail.Subject,
                AccountExistsEmail.BuildHtml(user.UserName, FrontendBaseUrl), AccountExistsEmail.Type);
            _logger.LogInformation("Account-exists email queued for user {UserId}", user.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to notify the owner of {Email} about a sign-up attempt", typedEmail);
        }
    }

    public async Task EnsureGuestUserAsync(string email, string password, int demoPropertyId)
    {
        try
        {
            var existing = await _userManager.FindByEmailAsync(email);
            if (existing == null)
            {
                _logger.LogInformation("Auto-provisioning guest user {Email} for demo property {PropertyId}.", email, demoPropertyId);

                var username = email.Split('@')[0];
                var user = new ApplicationUserIdentity
                {
                    UserName       = username,
                    Email          = email,
                    EmailConfirmed = true,
                    PropertyAccessList = new List<PropertyAccess>
                    {
                        new PropertyAccess
                        {
                            Id          = demoPropertyId,
                            IsActive    = true,
                            From        = DateTime.UtcNow,
                            To          = DateTime.UtcNow.AddYears(10),
                            CreatedDate = DateTime.UtcNow,
                            CreatedBy   = 0
                        }
                    }
                };

                var result = await _userManager.CreateAsync(user, password);

                if (!result.Succeeded)
                {
                    var errors = string.Join(", ", result.Errors.Select(e => e.Description));
                    _logger.LogError("Failed to auto-provision guest user {Email}: {Errors}", email, errors);
                    throw new InvalidOperationException($"Guest user provisioning failed: {errors}");
                }

                _logger.LogInformation("Guest user {Email} created successfully (id: {UserId}).", email, user.Id);

                await EnsureGuestMenuPermissionsAsync(user.Id);
            }
            else
            {
                _logger.LogDebug("Guest user {Email} already exists.", email);

                // Always ensure the existing guest user has access to the demo property.
                // This handles cases where the PropertyAccessList was lost (DB reset, redeployment, etc.).
                await _demoPropertyService.GrantUserAccessToPropertyAsync(existing.Id, demoPropertyId);

                // Always ensure the guest user has menu permissions.
                // This handles cases where MenuPermissions were lost (DB reset, redeployment, etc.)
                // or new menu items were added after the guest user was first provisioned.
                await EnsureGuestMenuPermissionsAsync(existing.Id);
            }

            // Always check the demo property — runs whether user is new or existing.
            // This handles the case where the property was deleted from MongoDB manually.
            await EnsureDemoPropertyAsync(demoPropertyId);

            // A property's rooms are stored in the Room collection only
            await EnsureDemoRoomsAsync(demoPropertyId);
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error while provisioning guest user {Email}.", email);
            throw;
        }
    }

    /// <summary>
    /// Grants the guest user read access to every visible navigation menu item.
    /// Idempotent — skips menus for which a permission already exists.
    /// </summary>
    private async Task EnsureGuestMenuPermissionsAsync(int userId)
    {
        try
        {
            var menusCollection = _mongoDatabase.GetCollection<BsonDocument>(PropertyMaster.Application.MongoCollections.MenuCollection);
            var visibleMenus = await menusCollection.Find(Builders<BsonDocument>.Filter.Eq("isVisible", true)).ToListAsync();

            if (visibleMenus.Count == 0)
            {
                _logger.LogWarning("No visible menu items found while provisioning menu permissions for guest user {UserId}.", userId);
                return;
            }

            var permissionsCollection = _mongoDatabase.GetCollection<BsonDocument>(PropertyMaster.Application.MongoCollections.MenuPermissionsCollection);
            var existingMenuIds = (await permissionsCollection
                    .Find(Builders<BsonDocument>.Filter.Eq("UserId", userId))
                    .ToListAsync())
                .Select(p => p.GetValue("MenuID", -1).ToInt32())
                .ToHashSet();

            var grantedCount = 0;
            foreach (var menu in visibleMenus)
            {
                var menuId = menu["_id"].AsInt32;
                if (existingMenuIds.Contains(menuId))
                    continue;

                await _mediator.Send(new PropertyMaster.Application.Common.MenuPermissions.CreateMenuPermissionCommand
                {
                    UserId = userId,
                    MenuId = menuId,
                    AccessLevel = "read",
                    IsActive = true,
                    From = DateTime.UtcNow,
                    To = DateTime.UtcNow.AddYears(10)
                });
                grantedCount++;
            }

            _logger.LogInformation("Ensured menu permissions for guest user {UserId} ({GrantedCount} new, {TotalCount} total visible menus).",
                userId, grantedCount, visibleMenus.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to provision menu permissions for guest user {UserId}.", userId);
        }
    }

    private async Task EnsureDemoPropertyAsync(int demoPropertyId)
    {
        var propertyCollection = _mongoDatabase.GetCollection<BsonDocument>("Property");
        var filter = Builders<BsonDocument>.Filter.Eq("_id", demoPropertyId);

        var exists = await propertyCollection.Find(filter).AnyAsync();
        if (exists)
        {
            _logger.LogDebug("Demo property {PropertyId} already exists — skipping.", demoPropertyId);
            return;
        }

        _logger.LogInformation("Auto-provisioning demo property {PropertyId}.", demoPropertyId);

        var now = DateTime.UtcNow;
        var propertyDoc = new BsonDocument
        {
            { "_id",            demoPropertyId },
            { "Name",           "The Grand Hotel - Demo" },
            { "Active",         true },
            { "PropertyCode",   "DEMO0001" },
            { "CompanyLogoURL", "https://placehold.co/200x200/4CAF50/white?text=DEMO" },
            // Its rooms are created in the Room collection by EnsureDemoRoomsAsync
            { "IsDemo",    true },
            { "IsDeleted", false },
            { "CreatedAt", now },
            { "CreatedBy", 0 }
        };

        await propertyCollection.InsertOneAsync(propertyDoc);
        _logger.LogInformation("Demo property {PropertyId} inserted successfully.", demoPropertyId);
    }

    // Rooms of a newly created demo property (RoomCode, RoomName)
    private static readonly (string Code, string Name)[] DefaultDemoRooms =
    {
        ("R101", "Standard Single"), ("R102", "Standard Double"), ("R201", "Deluxe King"),
        ("R202", "Deluxe Twin"), ("R301", "Junior Suite"), ("R401", "Presidential Suite")
    };

    /// <summary>
    /// A property's rooms are stored only in the Room collection (Room.PropertyId). When the demo property has no
    /// rooms there, creates the default demo rooms. Rooms get negative ids, like the demo property and demo
    /// bookings, so they never collide with ids from the Room counter.
    /// </summary>
    private async Task EnsureDemoRoomsAsync(int demoPropertyId)
    {
        try
        {
            var roomCollection = _mongoDatabase.GetCollection<BsonDocument>(PropertyMaster.Application.MongoCollections.RoomCollection);
            var notDeleted = Builders<BsonDocument>.Filter.Ne("IsDeleted", true);
            var hasRooms = await roomCollection
                .Find(Builders<BsonDocument>.Filter.And(Builders<BsonDocument>.Filter.Eq("PropertyId", demoPropertyId), notDeleted))
                .AnyAsync();
            if (hasRooms)
                return;

            // Next free negative id: below the lowest numeric id already in the collection
            var lowest = await roomCollection
                .Find(Builders<BsonDocument>.Filter.Type("_id", BsonType.Int32))
                .Sort(Builders<BsonDocument>.Sort.Ascending("_id"))
                .Limit(1)
                .FirstOrDefaultAsync();
            var nextId = Math.Min(lowest?["_id"].AsInt32 ?? 0, 0) - 1;

            var now = DateTime.UtcNow;
            var rooms = DefaultDemoRooms
                .Select(d => new BsonDocument
                {
                    { "_id", nextId-- },
                    { "PropertyId", demoPropertyId },
                    { "RoomCode", d.Code },
                    { "RoomName", d.Name },
                    { "Active", true },
                    { "CompanyLogoURL", string.Empty },
                    { "IsDemo", true },
                    { "IsDeleted", false },
                    { "CreatedAt", now },
                    { "CreatedBy", 0 }
                })
                .ToList();

            if (rooms.Count > 0)
            {
                await roomCollection.InsertManyAsync(rooms);
                _logger.LogInformation("Created {Count} demo rooms in the Room collection for demo property {PropertyId}.", rooms.Count, demoPropertyId);
            }
        }
        catch (Exception ex)
        {
            // Guest login must still work; the guest just sees no rooms until this succeeds
            _logger.LogError(ex, "Failed to provision demo rooms for demo property {PropertyId}.", demoPropertyId);
        }
    }

    /// <summary>The same for an unknown user and any link that doesn't work, so the answer doesn't show which accounts exist.</summary>
    public const string InvalidActivationLinkMessage =
        "This activation link is not valid or has expired. If you have already activated your account, sign in. Otherwise request a new link.";

    public async Task<(bool success, string message)> ConfirmEmail(int userId, string token)
    {
        try
        {
            _logger.LogInformation("Email confirmation attempt for user {UserId}", userId);

            // ⭐ HYBRID: Use Identity's UserManager
            var user = await _userManager.FindByIdAsync(userId.ToString());

            if (user == null)
            {
                _logger.LogWarning("Email confirmation failed: User {UserId} not found", userId);
                return (false, InvalidActivationLinkMessage);
            }

            // Decode URL-safe token back to Identity token.
            // Restore the Base64 padding that was stripped during encoding.
            var padded = token.Replace("-", "+").Replace("_", "/");
            var paddingNeeded = padded.Length % 4;
            if (paddingNeeded > 0) padded += new string('=', 4 - paddingNeeded);

            string decodedToken;
            try
            {
                decodedToken = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(padded));
            }
            catch (FormatException)
            {
                _logger.LogWarning("Email confirmation failed for user {UserId}: the token can't be read", userId);
                return (false, InvalidActivationLinkMessage);
            }

            // Already confirmed (the link was opened twice): only said to someone who has a valid link
            if (user.EmailConfirmed)
            {
                var validLink = await _userManager.VerifyUserTokenAsync(user, _userManager.Options.Tokens.EmailConfirmationTokenProvider,
                    UserManager<ApplicationUserIdentity>.ConfirmEmailTokenPurpose, decodedToken);
                _logger.LogInformation("User {UserId} email already confirmed (valid link: {ValidLink})", userId, validLink);
                return validLink ? (true, "Email already confirmed. You can log in now.") : (false, InvalidActivationLinkMessage);
            }

            // ⭐ HYBRID: Use Identity's built-in token verification
            var result = await _userManager.ConfirmEmailAsync(user, decodedToken);

            if (!result.Succeeded)
            {
                var errors = string.Join(", ", result.Errors.Select(e => e.Description));
                _logger.LogWarning("Email confirmation failed for user {UserId}: {Errors}", userId, errors);
                return (false, InvalidActivationLinkMessage);
            }

            _logger.LogInformation("Email confirmed successfully for user {UserId}", userId);
            return (true, "Email confirmed successfully! You can now log in.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error confirming email for user {UserId}", userId);
            return (false, "An error occurred while confirming your email. Please try again.");
        }
    }

    public async Task<(bool success, string message)> ResendActivationEmail(string email)
    {
        try
        {
            _logger.LogInformation("Resend activation email requested for {Email}", email);

            // ⭐ HYBRID: Use Identity's UserManager
            var user = await _userManager.FindByEmailAsync(email);

            if (user == null)
            {
                _logger.LogWarning("Resend activation failed: User with email {Email} not found", email);
                return (false, "No account found with this email address. Please sign up first.");
            }

            // Check if already confirmed
            if (user.EmailConfirmed)
            {
                _logger.LogInformation("Resend activation skipped: User {Email} already confirmed", email);
                return (true, "Your email is already confirmed. You can log in now.");
            }

            // Send to the address on the account, not the typed one: it is what the per-address limit counts,
            // so changing the letter case can't get round the limit.
            email = string.IsNullOrWhiteSpace(user.Email) ? email : user.Email;

            // Per-address limit (sign-up email included), so nobody can flood an inbox or use up the Resend quota.
            var recent = await _emailQueueService.CountRecentAsync(email, "activation", ActivationEmailWindow);
            if (recent >= MaxActivationEmailsPerWindow)
            {
                _logger.LogWarning("Resend activation refused for {Email}: {Count} activation emails in the last hour", email, recent);
                return (false, "Several activation emails were sent to this address in the last hour. Please check your inbox (and spam folder), or try again later.");
            }

            // ⭐ HYBRID: Generate new token using Identity
            var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);

            // Make token URL-safe
            var urlSafeToken = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(token))
                .Replace("+", "-")
                .Replace("/", "_")
                .Replace("=", "");

            // Queue activation email
            var activationLink = $"{FrontendBaseUrl}/activate?userId={user.Id}&token={urlSafeToken}";
            var htmlBody = ActivationEmail.BuildHtml(user.UserName, activationLink, isResend: true);

            await _emailQueueService.QueueEmailAsync(email, ActivationEmail.Subject, htmlBody, "activation");

            _logger.LogInformation("Activation email resent successfully for user {Email}", email);
            return (true, "Activation email sent! Please check your inbox.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error resending activation email for {Email}", email);
            return (false, "Failed to send activation email. Please try again later.");
        }
    }

    /// <summary>
    /// Find legacy users (created before hybrid approach) directly from MongoDB
    /// These users lack Identity fields like NormalizedEmail, SecurityStamp, etc.
    /// </summary>
    /// <summary>A property's name, to tell a new user which property they were linked to; null if it can't be read.</summary>
    private async Task<string?> PropertyNameAsync(int propertyId)
    {
        try
        {
            var property = await _mongoDatabase.GetCollection<BsonDocument>("Property")
                .Find(Builders<BsonDocument>.Filter.Eq("_id", propertyId)).FirstOrDefaultAsync();
            return property != null && property.TryGetValue("Name", out var name) && name.IsString && !string.IsNullOrWhiteSpace(name.AsString)
                ? name.AsString
                : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the name of property {PropertyId}", propertyId);
            return null;
        }
    }

    private async Task<(ApplicationUserIdentity? User, IMongoCollection<ApplicationUserIdentity>? Collection)> FindLegacyUserAsync(string email)
    {
        try
        {
            _logger.LogInformation("Attempting to find legacy user directly from MongoDB for email: {Email}", email);

            // Try both possible collection names that AspNetCore.Identity.MongoDbCore might use
            string[] possibleCollectionNames = { "Users", "ApplicationUser", "AspNetUsers" };

            foreach (var collectionName in possibleCollectionNames)
            {
                try
                {
                    _logger.LogInformation("Trying collection: {CollectionName}", collectionName);
                    var usersCollection = _mongoDatabase.GetCollection<ApplicationUserIdentity>(collectionName);

                    var filter = MongoDB.Driver.Builders<ApplicationUserIdentity>.Filter.Eq(u => u.Email, email);
                    var user = await usersCollection.Find(filter).FirstOrDefaultAsync();

                    if (user != null)
                    {
                        _logger.LogInformation("✅ Found legacy user in collection '{CollectionName}': UserId={UserId}, Email={Email}, EmailConfirmed={EmailConfirmed}", 
                            collectionName, user.Id, user.Email, user.EmailConfirmed);
                        return (user, usersCollection);
                    }
                    else
                    {
                        _logger.LogInformation("No user found in collection '{CollectionName}'", collectionName);
                    }
                }
                catch (Exception collEx)
                {
                    _logger.LogWarning(collEx, "Error querying collection '{CollectionName}'", collectionName);
                }
            }

            _logger.LogWarning("Legacy user not found in any collection for email: {Email}", email);
            return (null, null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error finding legacy user for email: {Email}", email);
            return (null, null);
        }
    }
}
