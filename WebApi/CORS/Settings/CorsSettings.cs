namespace PropertyMaster.Infrastructure.CORS.Settings;

// Used for binding allowed origins in a strongly typed manner
// from JSON configuration.
public class CorsSettings
{
    public string[] AllowedOrigins { get; init; } = null!;

    // Generated subdomain of our Static Web App (the first label of its default host name, e.g.
    // "mango-hill-0174c7e10"). When set, pull-request preview hosts of that app are also allowed.
    // Empty (the default) means previews are NOT allowed. Set from Terraform.
    public string? StaticWebAppPreviewPrefix { get; init; }
}
