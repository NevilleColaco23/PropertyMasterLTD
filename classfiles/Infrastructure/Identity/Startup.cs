using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Identity.Model;
using PropertyMaster.Infrastructure.Models;
using System.Diagnostics.CodeAnalysis;
using System.IdentityModel.Tokens.Jwt;

namespace PropertyMaster.Infrastructure.Identity;

[ExcludeFromCodeCoverage]
internal static class Startup
{
    public static void ConfigureServices(IServiceCollection services, IConfiguration _)
    {
        ConfigureServicesMongoDb(services, _);
    }

    private static void ConfigureServicesMongoDb(IServiceCollection services, IConfiguration _)
    {
        //var c = _.GetSection("AppSettings")?["MongoDb"];
        var settings = MongoClientSettings.FromConnectionString(_.GetConnectionString(GetValueString("MongoDb",_)));

        services.AddIdentity<ApplicationUserIdentity, ApplicationRoleIdentity>(options =>
        {
            // Require confirmed email before allowing sign-in
            options.SignIn.RequireConfirmedEmail = true;

            // User settings
            options.User.RequireUniqueEmail = true;

            // Password requirements (can be customized as needed)
            options.Password.RequireDigit = true;
            options.Password.RequiredLength = 8;
            options.Password.RequireNonAlphanumeric = false;
            options.Password.RequireUppercase = false;
            options.Password.RequireLowercase = false;

            // Lockout settings
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.AllowedForNewUsers = true;
        })
        .AddMongoDbStores<ApplicationUserIdentity, ApplicationRoleIdentity, int>
        (
            // The same database as everything else (WebApi/Startup.cs): AppSettings:MongoDbDatabaseName, default ListingDB
            _.GetConnectionString(GetValueString("MongoDb", _)), GetValueString("MongoDbDatabaseName", _) ?? "ListingDB"
        ).AddDefaultTokenProviders()
        .AddPasswordResetTokens();
    }

    public static string GetValueString(string keyName, IConfiguration _config, string sectionName = "AppSettings")
    {
        return sectionName == null ? _config[keyName] : _config.GetSection(sectionName)?[keyName];
    }
}
