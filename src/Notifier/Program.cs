using Microsoft.EntityFrameworkCore;
using Notifier;
using Notifier.Alerts;
using Notifier.Data;
using Notifier.Notifications;
using Shared.Email;
using Shared.Pulsar;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSingleton(NotifierOptions.FromConfiguration(builder.Configuration));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddPulsarClient(builder.Configuration);
builder.Services.AddEmailSending(builder.Configuration);
// Reads the API's database (users, subscriptions, preferences) and writes notifications; the API applies the migrations.
builder.Services.AddDbContext<NotifierDbContext>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

builder.Services.AddSingleton<NotificationIntake>();
builder.Services.AddHostedService<AlertConsumer>();
builder.Services.AddHostedService<NotificationDispatcher>();

builder.Build().Run();
