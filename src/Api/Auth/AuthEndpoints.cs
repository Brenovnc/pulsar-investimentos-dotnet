using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Api.Data;
using Microsoft.AspNetCore.Identity;

namespace Api.Auth;

public record RegisterRequest(string? Email, string? Password);
public record LoginRequest(string? Email, string? Password);
/// <summary>EmailConfirmed false: the interface shows a warning with "reenviar e-mail"; alerts are not e-mailed.</summary>
public record MeResponse(string Id, string Email, bool EmailConfirmed)
{
    public static MeResponse From(AppUser user) => new(user.Id, user.Email!, user.EmailConfirmed);
}

public static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth");

        // Call before the first POST (and the SPA keeps the cookie fresh after login/logout).
        group.MapGet("/csrf", (HttpContext ctx) => Results.Ok(new { token = CsrfTokens.Issue(ctx) }));

        // Read from the database: EmailConfirmed changes after sign-in, when the link in the e-mail is opened.
        group.MapGet("/me", async (ClaimsPrincipal principal, UserManager<AppUser> users) =>
            await users.GetUserAsync(principal) is { } user ? Results.Ok(MeResponse.From(user)) : Results.Unauthorized())
            .RequireAuthorization();

        // The link of the confirmation e-mail. A GET, so it cannot be CSRF-protected; it only proves the token.
        // Back to the interface, which reads ?emailConfirmed=ok|invalid.
        group.MapGet("/confirm-email", async (string? userId, string? code, EmailConfirmation confirmation) =>
            Results.Redirect(await confirmation.ConfirmAsync(userId, code) ? "/?emailConfirmed=ok" : "/?emailConfirmed=invalid"));

        group.MapPost("/resend-confirmation", async (ClaimsPrincipal principal, UserManager<AppUser> users,
            EmailConfirmation confirmation, ILoggerFactory loggers, CancellationToken ct) =>
        {
            if (await users.GetUserAsync(principal) is not { } user) return Results.Unauthorized();
            if (user.EmailConfirmed)
                return Results.Json(new { title = "E-mail already confirmed." }, statusCode: StatusCodes.Status409Conflict);
            if (!await TrySendConfirmationAsync(confirmation, user, loggers, ct))
                return Results.Json(new { title = "Could not send the e-mail now. Try again in a few minutes." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            return Results.NoContent();
        }).RequireAuthorization().RequireRateLimiting(RateLimitPolicy);

        group.MapPost("/register", async (RegisterRequest req, UserManager<AppUser> users, SignInManager<AppUser> signIn,
            EmailConfirmation confirmation, ILoggerFactory loggers, HttpContext ctx) =>
        {
            var errors = new Dictionary<string, string[]>();
            if (string.IsNullOrWhiteSpace(req.Email) || !new EmailAddressAttribute().IsValid(req.Email))
                errors["email"] = ["Enter a valid e-mail."];
            if (string.IsNullOrEmpty(req.Password))
                errors["password"] = ["Password is required."];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var user = new AppUser { UserName = req.Email!.Trim(), Email = req.Email.Trim() };
            var result = await users.CreateAsync(user, req.Password!);
            if (!result.Succeeded)
            {
                return Results.ValidationProblem(result.Errors
                    .GroupBy(e => e.Code.Contains("Password") ? "password" : "email")
                    .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()));
            }

            // The account works right away; a failed send is logged and the interface offers "reenviar e-mail".
            await TrySendConfirmationAsync(confirmation, user, loggers, ctx.RequestAborted);
            await SignInAndRefreshCsrf(user, signIn, ctx);
            return Results.Created("/api/auth/me", MeResponse.From(user));
        }).RequireRateLimiting(RateLimitPolicy);

        group.MapPost("/login", async (LoginRequest req, UserManager<AppUser> users, SignInManager<AppUser> signIn, HttpContext ctx) =>
        {
            var user = string.IsNullOrWhiteSpace(req.Email) ? null : await users.FindByEmailAsync(req.Email.Trim());
            // Same answer for unknown e-mail and wrong password.
            var invalid = Results.Json(new { title = "Invalid e-mail or password." }, statusCode: StatusCodes.Status401Unauthorized);
            if (user is null || string.IsNullOrEmpty(req.Password)) return invalid;

            var result = await signIn.CheckPasswordSignInAsync(user, req.Password, lockoutOnFailure: true);
            if (result.IsLockedOut)
                return Results.Json(new { title = "Too many attempts. Try again in a few minutes." }, statusCode: StatusCodes.Status429TooManyRequests);
            if (!result.Succeeded) return invalid;

            await SignInAndRefreshCsrf(user, signIn, ctx);
            return Results.Ok(MeResponse.From(user));
        }).RequireRateLimiting(RateLimitPolicy);

        group.MapPost("/logout", async (SignInManager<AppUser> signIn, HttpContext ctx) =>
        {
            await signIn.SignOutAsync();
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity());
            CsrfTokens.Issue(ctx);
            return Results.NoContent();
        });
    }

    private static async Task<bool> TrySendConfirmationAsync(EmailConfirmation confirmation, AppUser user, ILoggerFactory loggers,
        CancellationToken ct)
    {
        try
        {
            await confirmation.SendAsync(user, ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            loggers.CreateLogger(typeof(AuthEndpoints)).LogWarning(ex, "Could not send the confirmation e-mail to user {UserId}", user.Id);
            return false;
        }
    }

    private static async Task SignInAndRefreshCsrf(AppUser user, SignInManager<AppUser> signIn, HttpContext ctx)
    {
        await signIn.SignInAsync(user, isPersistent: false);
        ctx.User = await signIn.CreateUserPrincipalAsync(user);
        CsrfTokens.Issue(ctx);
    }
}
