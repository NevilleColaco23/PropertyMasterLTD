using System.Text.RegularExpressions;

namespace PropertyMaster.Infrastructure.CORS;

/// <summary>
/// Decides whether a browser origin may call the API.
/// An origin is allowed if it is one of the exact configured origins, or (only when a preview prefix is
/// configured) a pull-request preview host of OUR Static Web App:
/// <c>https://{prefix}-{pr number}.{region}[.{n}].azurestaticapps.net</c>.
/// There is deliberately no wildcard on azurestaticapps.net: anyone can create a Static Web App there.
/// The prefix is the generated subdomain of our app (the first label of its default host name), which
/// Azure assigns and nobody else can register.
/// </summary>
public sealed class CorsOriginValidator
{
    private static readonly Regex ValidPrefix = new("^[a-z0-9]([a-z0-9-]*[a-z0-9])?$", RegexOptions.Compiled);

    private readonly HashSet<string> _exactOrigins;
    private readonly Regex? _previewHost;

    public CorsOriginValidator(IEnumerable<string>? allowedOrigins, string? previewPrefix)
    {
        _exactOrigins = new HashSet<string>(
            (allowedOrigins ?? Enumerable.Empty<string>())
                .Where(o => !string.IsNullOrWhiteSpace(o))
                .Select(o => o.Trim().TrimEnd('/')),
            StringComparer.OrdinalIgnoreCase);

        var prefix = previewPrefix?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(prefix) && ValidPrefix.IsMatch(prefix))
        {
            _previewHost = new Regex(
                $@"^{Regex.Escape(prefix)}-[0-9]+\.[a-z0-9-]+(\.[0-9]+)?\.azurestaticapps\.net$",
                RegexOptions.Compiled | RegexOptions.CultureInvariant);
        }
    }

    public bool IsAllowed(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin))
        {
            return false;
        }

        if (_exactOrigins.Contains(origin.TrimEnd('/')))
        {
            return true;
        }

        if (_previewHost == null
            || !Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        // The origin must be exactly "https://host": no port, user info, path, query or fragment.
        if (!string.Equals(origin.TrimEnd('/'), $"https://{uri.Host}", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return _previewHost.IsMatch(uri.Host.ToLowerInvariant());
    }
}
