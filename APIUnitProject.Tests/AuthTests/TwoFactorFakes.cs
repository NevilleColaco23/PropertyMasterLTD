using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PropertyMaster.Infrastructure.Authentication.TwoFactor;
using PropertyMaster.Infrastructure.Models;

namespace APIUnitProject.Tests.AuthTests
{
    /// <summary>The store's rules in memory, over one user object that holds the failed count and the lock.</summary>
    internal sealed class InMemoryTwoFactorStore : ITwoFactorStore
    {
        private readonly ApplicationUserIdentity _user;
        public InMemoryTwoFactorStore(ApplicationUserIdentity user) => _user = user;

        public Dictionary<int, TwoFactorLogin> Logins { get; } = new();
        public string? KeyCheck { get; set; }

        private TwoFactorLogin? On(int id) => Logins.GetValueOrDefault(id) is { Enabled: true } l ? l : null;
        private static bool Ticket(TwoFactorLogin l, string? id)
        {
            if (id != null && l.UsedTickets.Contains(id)) return false;
            if (id != null) l.UsedTickets.Add(id);
            return true;
        }

        public Task<TwoFactorLogin?> GetAsync(int userId) => Task.FromResult(Logins.GetValueOrDefault(userId));
        public Task<IReadOnlyCollection<int>> EnabledUserIdsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyCollection<int>>(Logins.Values.Where(l => l.Enabled).Select(l => l.UserId).ToList());

        public Task<bool> SaveSetupAsync(TwoFactorLogin setup)
        {
            if (On(setup.UserId) != null) return Task.FromResult(false);
            Logins[setup.UserId] = setup;
            return Task.FromResult(true);
        }

        public Task<bool> EnableAsync(int userId, string key, long step, string salt, List<string> hashes, DateTime now)
        {
            var l = Logins[userId];
            if (l.Enabled || l.Key != key) return Task.FromResult(false);
            (l.Enabled, l.EnabledAt, l.SetupUntil, l.LastStep, l.RecoverySalt, l.RecoveryHashes) = (true, now, null, step, salt, hashes);
            return Task.FromResult(true);
        }

        public Task<bool> UseStepAsync(int userId, string key, long step, string? ticketId)
        {
            if (On(userId) is not { } l || l.Key != key || l.LastStep >= step || !Ticket(l, ticketId)) return Task.FromResult(false);
            l.LastStep = step;
            return Task.FromResult(true);
        }

        public Task<bool> UseRecoveryCodeAsync(int userId, string hash, string? ticketId) =>
            Task.FromResult(On(userId) is { } l && l.RecoveryHashes.Contains(hash) && Ticket(l, ticketId) && l.RecoveryHashes.Remove(hash));

        public Task<bool> ReplaceRecoveryCodesAsync(int userId, string salt, List<string> hashes)
        {
            if (On(userId) is not { } l) return Task.FromResult(false);
            (l.RecoverySalt, l.RecoveryHashes) = (salt, hashes);
            return Task.FromResult(true);
        }

        public Task<bool> RemoveAsync(int userId) => Task.FromResult(On(userId) != null && Logins.Remove(userId));
        public Task<string?> KeyCheckAsync() => Task.FromResult(KeyCheck);
        public Task<string> AddKeyCheckAsync(string value) => Task.FromResult(KeyCheck ??= value);

        public Task<CodeAttempt?> StartAttemptAsync(int userId, LockoutOptions limits)
        {
            _user.AccessFailedCount++;
            return Task.FromResult(_user.LockoutEnd > DateTimeOffset.UtcNow ? null : new CodeAttempt(userId, _user.AccessFailedCount, _user.LockoutEnd));
        }

        public Task<bool> FailAttemptAsync(CodeAttempt attempt, LockoutOptions limits)
        {
            if (attempt.FailedCount < limits.MaxFailedAccessAttempts) return Task.FromResult(false);
            (_user.LockoutEnd, _user.AccessFailedCount) = (DateTimeOffset.UtcNow.Add(limits.DefaultLockoutTimeSpan), 0);
            return Task.FromResult(true);
        }

        public Task ClearAttemptsAsync(int userId) { _user.AccessFailedCount = 0; return Task.CompletedTask; }
    }

    internal sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Lines { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> text) =>
            Lines.Add(text(state, ex) + ex);
    }

    /// <summary>The real two-step service for user 7, with a clock the test moves.</summary>
    internal sealed class TwoFactorHarness
    {
        public const string Secret = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";
        public const string OtherSecret = "HwECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";

        public ApplicationUserIdentity User { get; }
        public InMemoryTwoFactorStore Store { get; }
        public FakeClock Clock { get; } = new();
        public ListLogger<TwoFactorService> Log { get; } = new();
        public TwoFactorService Service { get; }
        private readonly EphemeralDataProtectionProvider _protection = new();

        public TwoFactorHarness(ApplicationUserIdentity? user = null, string? secret = Secret)
        {
            User = user ?? new ApplicationUserIdentity { Id = 7, UserName = "owner", Email = "owner@example.test", EmailConfirmed = true, SecurityStamp = "stamp" };
            Store = new InMemoryTwoFactorStore(User);
            Service = With(secret);
        }

        /// <summary>Another API on the same database, with its own secret.</summary>
        public TwoFactorService With(string? secret) => new(Store, Protector(secret), _protection, Options.Create(new IdentityOptions
        {
            Lockout = new LockoutOptions { MaxFailedAccessAttempts = 5, DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15) }
        }), Clock, Log);

        public static TwoFactorKeyProtector Protector(string? secret) => new(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [TwoFactorKeyProtector.SettingName] = secret }).Build(), new ListLogger<TwoFactorKeyProtector>());

        /// <summary>The app's code now, or some steps away from now.</summary>
        public string Code(int steps = 0) =>
            Totp.Code(Protector(Secret).Unprotect(User.Id, Store.Logins[User.Id].Key)!, Totp.StepAt(Clock.Time) + steps);

        /// <summary>A code that is not valid now.</summary>
        public string WrongCode() => Enumerable.Range(0, 10).Select(i => i.ToString("D6")).First(c => Enumerable.Range(-3, 7).All(s => Code(s) != c));

        /// <summary>Switches it on, and moves the clock on so the next code is a new one.</summary>
        public async Task<IReadOnlyList<string>> SwitchOn()
        {
            Assert.NotNull(await Service.StartSetupAsync(User));
            var (result, codes) = await Service.FinishSetupAsync(User, Code());
            Assert.Equal(TwoFactorCheck.Accepted, result);
            Clock.Advance(TimeSpan.FromMinutes(2));
            return codes;
        }
    }
}
