using CepWorker;
using Shared.Pulsar;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddPulsarClient(builder.Configuration);
builder.Services.AddSingleton<CepSubscriptionsFollower>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<CepSubscriptionsFollower>());
builder.Services.AddHostedService<QuoteConsumer>();

builder.Build().Run();
