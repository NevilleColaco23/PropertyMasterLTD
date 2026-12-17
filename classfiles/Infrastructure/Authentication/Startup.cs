using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using PropertyMaster.Infrastructure.Authentication.Settings;
using System.IdentityModel.Tokens.Jwt;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.External.Services;
using PropertyMaster.Infrastructure.Authentication.RefreshTokens;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using System.Diagnostics.CodeAnalysis;

namespace PropertyMaster.Infrastructure.Authentication;

[ExcludeFromCodeCoverage]
internal static class Startup
{
    public static void ConfigureServices(this IServiceCollection services, IConfiguration configuration)
    {
        // Core
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<ITokenService, JwtTokenService>();
        services.AddMemoryCache();
        services.AddScoped<IDeactivatedAccountCheck, DeactivatedAccountCheck>();
        services.AddScoped<PropertyMaster.Application.UserAccounts.IUserAccountAdmin, UserAccountAdmin>();
        services.RegisterMyOptions<AuthenticationSettings>();

        services.AddOptions<TokenLifetimeSettings>()
            .BindConfiguration(TokenLifetimeSettings.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<TokenLifetimeSettings>>().Value);

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IRefreshTokenStore, MongoRefreshTokenStore>();
        services.AddScoped<IRefreshTokenService, RefreshTokenService>();

        // Check if the application is running as a console app
        bool isConsoleApp = configuration.GetValue<bool>("IsConsoleApp");
        if (!isConsoleApp)
        {
            ConfigureLocalJwtAuthentication(services, configuration.GetMyOptions<AuthenticationSettings>());
            services.AddHostedService<RefreshTokenIndexInitializer>();
        }

        // External
        services.RegisterMyOptions<ExternalAuthenticationSettings>();
        services.AddScoped<IExternalAuthenticationVerifier, ExternalAuthenticationVerifier>();
        services.AddScoped<IExternalSignInService, ExternalSignInService>();
    }

    public static void Configure(IApplicationBuilder app)
    {
        app.UseAuthentication();
        app.UseAuthorization();
    }

    /// <summary>
    /// Adds local JWT token based authentication.
    /// Doesn't rely on any external identity provider or authority.
    /// </summary>
    private static void ConfigureLocalJwtAuthentication(IServiceCollection services, AuthenticationSettings authSettings)
    {
        // Prevents the mapping of sub claim into archaic SOAP NameIdentifier.
        JwtSecurityTokenHandler.DefaultMapInboundClaims = false;

        services
            .AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(options =>
            {
                options.Events = new JwtBearerEvents()
                {
#if DEBUG
                    OnMessageReceived = ctx =>
                    {
                        // Break here to debug JWT authentication.
                        return Task.FromResult(true);
                    },
#endif
                    // A login deactivated in User Account Master: its still-valid token stops working too
                    // (checked at most once a minute per user, see DeactivatedAccountCheck)
                    OnTokenValidated = async ctx =>
                    {
                        var sub = ctx.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
                        if (int.TryParse(sub, out var userId)
                            && await ctx.HttpContext.RequestServices.GetRequiredService<IDeactivatedAccountCheck>().IsDeactivatedAsync(userId))
                        {
                            ctx.Fail("This account has been deactivated.");
                        }
                    }
                };

                options.RequireHttpsMetadata = false;
                options.SaveToken = true;
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = authSettings.JwtIssuer,

                    ValidateAudience = true,
                    ValidAudience = authSettings.JwtIssuer,

                    // Validate signing key instead of asking authority if signing is valid,
                    // since we're skipping on separate identity provider for the purpose of this simple showcase API.
                    // For the same reason we're using symmetric key, while in case of a separate identity provider - even if we wanted local key validation - we'd have only the public key of a public/private keypair.
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(authSettings.JwtSigningKey),
                    ClockSkew = TimeSpan.FromSeconds(30),

                    RequireExpirationTime = true,
                    ValidateLifetime = true,
                };
            });
    }
}
