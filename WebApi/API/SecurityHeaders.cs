namespace PropertyMaster.WebApi.API
{
    /// <summary>
    /// Headers every answer of the API gets, errors and Swagger included. The web app has its own in
    /// staticwebapp.config.json. HSTS only in Production: on a developer's machine it would force https on localhost.
    /// </summary>
    public static class SecurityHeaders
    {
        public const string Hsts = "max-age=31536000";

        public static IApplicationBuilder UseMySecurityHeaders(this IApplicationBuilder app, IHostEnvironment environment)
        {
            var isProduction = environment.IsProduction();
            return app.Use((context, next) =>
            {
                // When the answer starts, so that they are still there after the error handling has cleared it
                context.Response.OnStarting(() =>
                {
                    var headers = context.Response.Headers;
                    headers["X-Content-Type-Options"] = "nosniff";
                    headers["X-Frame-Options"] = "DENY";
                    headers["Referrer-Policy"] = "no-referrer";
                    // Written directly: UseHsts skips it when the host has already ended the https connection
                    if (isProduction) headers["Strict-Transport-Security"] = Hsts;
                    return Task.CompletedTask;
                });
                return next(context);
            });
        }
    }
}
