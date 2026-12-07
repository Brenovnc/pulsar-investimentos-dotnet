using System.Security.Claims;
using System.Threading.RateLimiting;
using Api.Alerts;
using Api.Auth;
using Api.Config;
using Api.Data;
using Api.Network;
using Api.Preferences;
using Api.Pulsar;
using Api.Quotes;
using Api.Realtime;
using Api.Subscriptions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Shared.Email;
using Shared.Pulsar;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddPulsarClient(builder.Configuration);
builder.Services.AddQuotePublishing();
builder.Services.Configure<TopicSettings>(builder.Configuration.GetSection(TopicSettings.Section));
builder.Services.AddHttpClient<PulsarAdminClient>(http =>
    {
        http.BaseAddress = new Uri(builder.Configuration.GetSection(PulsarOptions.Section).Get<PulsarOptions>()?.AdminUrl
                                   ?? new PulsarOptions().AdminUrl);
        http.Timeout = TimeSpan.FromMinutes(3); // above all attempts together; each one has its own timeout below
    })
    // Transient errors (network, 5xx, 408, 429, timeout) are retried with growing, jittered delays (~1 s, 2 s, 4 s, 8 s).
    // Creating a Function is safe to repeat: "already exists" counts as success.
    .AddResilienceHandler("pulsar-admin", pipeline => pipeline
        .AddRetry(new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = 4,
            Delay = TimeSpan.FromSeconds(1),
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,
        })
        .AddTimeout(TimeSpan.FromSeconds(30)));
builder.Services.AddTransient<IPriceFunctions, PulsarPriceFunctions>();
builder.Services.AddSingleton<PriceFunctionsReconciler>();
builder.Services.AddSingleton<IDesiredAssetsPublisher, PulsarDesiredAssetsPublisher>();
builder.Services.AddSingleton<DesiredAssetsReconciler>();
builder.Services.AddSingleton<ICepSubscriptionsPublisher, PulsarCepSubscriptionsPublisher>();
builder.Services.AddSingleton<CepSubscriptionsReconciler>();
builder.Services.AddHostedService<PulsarStartup>();

// Real time: alerts (stored, then pushed to the owner), live prices per asset group and price-source status.
builder.Services.AddSignalR();
builder.Services.AddSingleton<MarketConnections>();
builder.Services.AddSingleton<SystemStatusBoard>();
builder.Services.AddSingleton<RecentQuotes>();
builder.Services.AddSingleton<AlertStore>();
builder.Services.AddHostedService<AlertConsumer>();
builder.Services.AddHostedService<LivePriceRelay>();
builder.Services.AddHostedService<SystemStatusRelay>();

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

builder.Services
    .AddIdentityCore<AppUser>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.Password.RequiredLength = 8;
        o.Password.RequireDigit = false;
        o.Password.RequireLowercase = false;
        o.Password.RequireUppercase = false;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        // An unconfirmed account signs in and creates subscriptions; only alert e-mails wait for the confirmation.
        o.SignIn.RequireConfirmedEmail = false;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders(); // e-mail confirmation tokens

builder.Services.AddEmailSending(builder.Configuration);
builder.Services.AddScoped<EmailConfirmation>();

// Keys in Postgres and a fixed application name (by default it derives from the content path): a recreated or
// second API instance reads the same key ring, so sessions and confirmation links stay valid.
builder.Services.AddDataProtection()
    .SetApplicationName("pulsar-investimentos")
    .PersistKeysToDbContext<AppDbContext>();

builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = "pulsar.auth";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest; // plain http locally; nginx/TLS in front otherwise
    o.ExpireTimeSpan = TimeSpan.FromDays(7);
    o.SlidingExpiration = true;
    // An API answers with status codes, not redirects to a login page.
    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
});
builder.Services.AddAuthorization();

builder.Services.AddAntiforgery(o =>
{
    o.HeaderName = CsrfTokens.HeaderName;
    o.Cookie.Name = "pulsar.csrf";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
});

// Attempt limit for login and sign-up, per client IP (account lockout above covers per-user guessing).
var authPermitLimit = builder.Configuration.GetValue("RateLimit:AuthPermitLimit", 10);
// "Simular cotação" sends per user and minute.
var simulatePermitLimit = builder.Configuration.GetValue("RateLimit:SimulateQuotePermitLimit", 6);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(AuthEndpoints.RateLimitPolicy, ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = authPermitLimit, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy(QuoteEndpoints.SimulateRateLimitPolicy, ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = simulatePermitLimit, Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.AddSingleton(SubscriptionLimits.From(builder.Configuration));

builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("postgres");

var app = builder.Build();

// Behind nginx the client IP arrives in X-Forwarded-For. It is believed only from the configured proxies; with the API
// port published (several machines) anyone else could otherwise forge it and sidestep the attempt limit.
app.UseForwardedHeaders(TrustedProxies.Options(app.Configuration));

if (app.Configuration.GetValue<bool>("APPLY_MIGRATIONS"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();

    // Before the background services start, so the first reconciliation already sees the demo subscriptions.
    if (app.Configuration.GetValue<bool>("SEED_DEMO"))
        await DemoSeed.EnsureAsync(scope.ServiceProvider, app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DemoSeed)));
}

app.UseHubOriginCheck();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter(); // after authentication: the simulate-quote limit is per user
app.UseCsrfValidation();

app.MapHealthChecks("/health");
app.MapConfigEndpoints();
app.MapAuthEndpoints();
app.MapSubscriptionEndpoints();
app.MapQuoteEndpoints();
app.MapAlertEndpoints();
app.MapEmailPreferenceEndpoints();
app.MapHub<MarketHub>(MarketHub.Path);

app.Run();

public partial class Program;
