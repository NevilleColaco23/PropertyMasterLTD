using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using PropertyMaster.Infrastructure.Filters;

namespace PropertyMaster.Infrastructure.Authentication;

[ExcludeFromCodeCoverage]
internal static class ApiStartup
{
    public static void AddMyApi(this IServiceCollection services)
    {
        services.AddHealthChecks();

        // Register Activity Logging Filter as Scoped (important for DI)
        services.AddScoped<ActivityLoggingActionFilter>();

        services.AddControllers(options =>
        {
            // Add activity logging filter globally using ServiceFilter
            options.Filters.Add<ActivityLoggingActionFilter>();
        })
            .AddControllersAsServices()
            .AddJsonOptions(c =>
                c.JsonSerializerOptions.PropertyNamingPolicy
                    = JsonNamingPolicy.CamelCase); // Supposed to be default, but just to make sure.
    }

    /// <summary>
    /// Depends on UseRouting() being called before calling this method.
    /// </summary>
    public static void UseMyApi(this IApplicationBuilder app)
    {
        app.UseEndpoints(endpoints =>
        {
            endpoints.MapControllers();
            endpoints.MapHealthChecks("/health").AllowAnonymous(); // polled by the deploy workflow

            // Deployed version, stamped by the deploy workflow ("dev" locally). Shown on the login page.
            // Newer SDKs append "+<commit>", which is dropped here.
            var version = typeof(ApiStartup).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "dev";
            endpoints.MapGet("/api/v1/version", () => Results.Json(new { version })).AllowAnonymous();
        });
    }
}
