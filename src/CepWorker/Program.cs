using Shared.Pulsar;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddPulsarClient(builder.Configuration);
builder.Services.AddPulsarConnectionLogger("CepWorker");

builder.Build().Run();
