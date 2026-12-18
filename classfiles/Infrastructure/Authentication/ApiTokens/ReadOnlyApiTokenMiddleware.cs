using Microsoft.AspNetCore.Http;

namespace PropertyMaster.Infrastructure.Authentication.ApiTokens;

/// <summary>
/// A read-only API token may only read: any request other than GET, HEAD or OPTIONS made with one is refused
/// with 403 before it reaches an endpoint. Runs right after authentication, so it covers every controller,
/// including ones added later.
/// </summary>
public class ReadOnlyApiTokenMiddleware
{
    private readonly RequestDelegate _next;

    public ReadOnlyApiTokenMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        if (ApiTokenClaims.IsApiToken(context.User) && !IsReadOnlyMethod(context.Request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { message = "This API token is read-only." });
            return;
        }

        await _next(context);
    }

    private static bool IsReadOnlyMethod(string method) =>
        HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);
}
