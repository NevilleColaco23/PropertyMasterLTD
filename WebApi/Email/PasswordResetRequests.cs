using System.Threading.Channels;
using PropertyMaster.Infrastructure.Authentication.Core.Services;

namespace PropertyMaster.WebApi.Email
{
    public interface IPasswordResetRequests
    {
        /// <summary>Takes the request and returns at once.</summary>
        void Add(string email);
    }

    /// <summary>
    /// Handles "forgot password" requests one by one after the API has answered, so neither the answer nor its response
    /// time says whether the address has an account. Requests are kept in memory: one lost in a restart is asked for again.
    /// </summary>
    public class PasswordResetRequests : BackgroundService, IPasswordResetRequests
    {
        private readonly Channel<string> _requests = Channel.CreateBounded<string>(
            new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<PasswordResetRequests> _logger;

        public PasswordResetRequests(IServiceScopeFactory scopes, ILogger<PasswordResetRequests> logger)
        {
            _scopes = scopes;
            _logger = logger;
        }

        public void Add(string email) => _requests.Writer.TryWrite(email);

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await foreach (var email in _requests.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<IPasswordResetService>().RequestAsync(email);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "A password reset request failed");
                }
            }
        }
    }
}
