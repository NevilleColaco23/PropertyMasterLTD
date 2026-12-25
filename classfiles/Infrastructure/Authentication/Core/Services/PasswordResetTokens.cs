using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PropertyMaster.Infrastructure.Models;

namespace PropertyMaster.Infrastructure.Authentication.Core.Services;

/// <summary>Reset links live for 1 hour, as their email says. Activation links keep Identity's default of 1 day.</summary>
public class PasswordResetTokenOptions : DataProtectionTokenProviderOptions
{
    public PasswordResetTokenOptions()
    {
        Name = PasswordResetTokens.ProviderName;
        TokenLifespan = TimeSpan.FromHours(1);
    }
}

public class PasswordResetTokenProvider : DataProtectorTokenProvider<ApplicationUserIdentity>
{
    public PasswordResetTokenProvider(IDataProtectionProvider protection, IOptions<PasswordResetTokenOptions> options,
        ILogger<DataProtectorTokenProvider<ApplicationUserIdentity>> logger) : base(protection, options, logger) { }
}

public static class PasswordResetTokens
{
    public const string ProviderName = "PasswordReset";

    /// <summary>Makes Identity use the 1-hour provider for password reset tokens.</summary>
    public static IdentityBuilder AddPasswordResetTokens(this IdentityBuilder builder)
    {
        builder.Services.Configure<IdentityOptions>(o => o.Tokens.PasswordResetTokenProvider = ProviderName);
        return builder.AddTokenProvider<PasswordResetTokenProvider>(ProviderName);
    }
}
