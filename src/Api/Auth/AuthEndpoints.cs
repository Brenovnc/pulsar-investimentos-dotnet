using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Api.Data;
using Microsoft.AspNetCore.Identity;

namespace Api.Auth;

public record RegisterRequest(string? Email, string? Password);
public record LoginRequest(string? Email, string? Password);
public record MeResponse(string Id, string Email);

public static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth");

        // Call before the first POST (and the SPA keeps the cookie fresh after login/logout).
        group.MapGet("/csrf", (HttpContext ctx) => Results.Ok(new { token = CsrfTokens.Issue(ctx) }));

        group.MapGet("/me", (ClaimsPrincipal user) =>
            Results.Ok(new MeResponse(user.FindFirstValue(ClaimTypes.NameIdentifier)!, user.FindFirstValue(ClaimTypes.Email)!)))
            .RequireAuthorization();

        group.MapPost("/register", async (RegisterRequest req, UserManager<AppUser> users, SignInManager<AppUser> signIn, HttpContext ctx) =>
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

            // Without e-mail confirmation (Phase 5) the new account is signed in right away.
            if (signIn.Options.SignIn.RequireConfirmedEmail)
                return Results.Accepted(value: new { message = "Confirm your e-mail to sign in." });

            await SignInAndRefreshCsrf(user, signIn, ctx);
            return Results.Created("/api/auth/me", new MeResponse(user.Id, user.Email!));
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
            if (result.IsNotAllowed)
                return Results.Json(new { title = "Confirm your e-mail before signing in." }, statusCode: StatusCodes.Status403Forbidden);
            if (!result.Succeeded) return invalid;

            await SignInAndRefreshCsrf(user, signIn, ctx);
            return Results.Ok(new MeResponse(user.Id, user.Email!));
        }).RequireRateLimiting(RateLimitPolicy);

        group.MapPost("/logout", async (SignInManager<AppUser> signIn, HttpContext ctx) =>
        {
            await signIn.SignOutAsync();
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity());
            CsrfTokens.Issue(ctx);
            return Results.NoContent();
        });
    }

    private static async Task SignInAndRefreshCsrf(AppUser user, SignInManager<AppUser> signIn, HttpContext ctx)
    {
        await signIn.SignInAsync(user, isPersistent: false);
        ctx.User = await signIn.CreateUserPrincipalAsync(user);
        CsrfTokens.Issue(ctx);
    }
}
