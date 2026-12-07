using System.Security.Claims;
using Api.Data;
using Microsoft.EntityFrameworkCore;
using Shared.Notifications;

namespace Api.Preferences;

/// <summary>Frequency: immediate, hourly or daily (lowercase, like the price rules).</summary>
public record EmailPreferencesDto(bool? Enabled, string? Frequency);

public static class EmailPreferenceEndpoints
{
    private static readonly Dictionary<string, EmailFrequency> Frequencies = new()
    {
        ["immediate"] = EmailFrequency.Immediate,
        ["hourly"] = EmailFrequency.Hourly,
        ["daily"] = EmailFrequency.Daily,
    };

    public static void MapEmailPreferenceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/preferences/email").RequireAuthorization();

        // Without a saved row the defaults apply: enabled, immediate (the notifier reads the table the same way).
        group.MapGet("/", async (ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var pref = await db.EmailPreferences.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == UserId(user), ct)
                       ?? new EmailPreference { UserId = UserId(user) };
            return Results.Ok(ToDto(pref));
        });

        // Applies to alerts that arrive from now on; alerts already waiting for a digest keep their time.
        group.MapPut("/", async (EmailPreferencesDto req, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var errors = new Dictionary<string, string[]>();
            if (req.Enabled is null) errors["enabled"] = ["Enabled is required."];
            if (req.Frequency is null || !Frequencies.TryGetValue(req.Frequency.Trim().ToLowerInvariant(), out _))
                errors["frequency"] = ["Frequency must be immediate, hourly or daily."];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var userId = UserId(user);
            var pref = await db.EmailPreferences.FirstOrDefaultAsync(p => p.UserId == userId, ct);
            if (pref is null)
            {
                pref = new EmailPreference { UserId = userId };
                db.EmailPreferences.Add(pref);
            }
            pref.Enabled = req.Enabled!.Value;
            pref.Frequency = Frequencies[req.Frequency!.Trim().ToLowerInvariant()];
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(pref));
        });
    }

    private static EmailPreferencesDto ToDto(EmailPreference p) => new(p.Enabled, p.Frequency.ToString().ToLowerInvariant());

    private static string UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;
}
