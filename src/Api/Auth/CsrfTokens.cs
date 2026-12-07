using Microsoft.AspNetCore.Antiforgery;

namespace Api.Auth;

/// <summary>
/// CSRF protection for a SPA served from the same origin (double-submit style):
/// the server sets a JS-readable XSRF-TOKEN cookie and the client echoes it in the X-XSRF-TOKEN header
/// on every unsafe request. The token is bound to the current user, so a new one is issued on login/logout.
/// </summary>
public static class CsrfTokens
{
    public const string HeaderName = "X-XSRF-TOKEN";
    public const string CookieName = "XSRF-TOKEN";

    public static string Issue(HttpContext ctx)
    {
        var tokens = ctx.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(ctx);
        ctx.Response.Cookies.Append(CookieName, tokens.RequestToken!, new CookieOptions
        {
            HttpOnly = false, // the SPA must read it
            SameSite = SameSiteMode.Strict,
            Secure = ctx.Request.IsHttps,
            Path = "/",
        });
        return tokens.RequestToken!;
    }

    /// <summary>Rejects POST/PUT/PATCH/DELETE under /api without a valid token.</summary>
    public static IApplicationBuilder UseCsrfValidation(this IApplicationBuilder app) =>
        app.Use(async (ctx, next) =>
        {
            var unsafeMethod = !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method)
                               && !HttpMethods.IsOptions(ctx.Request.Method);
            if (unsafeMethod && ctx.Request.Path.StartsWithSegments("/api"))
            {
                var antiforgery = ctx.RequestServices.GetRequiredService<IAntiforgery>();
                if (!await antiforgery.IsRequestValidAsync(ctx))
                {
                    ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await ctx.Response.WriteAsJsonAsync(new { title = "Invalid or missing CSRF token." });
                    return;
                }
            }
            await next();
        });
}
