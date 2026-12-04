using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);

builder.AddMQTTnetClient("mqtt");
builder.Services.AddHostedService<MqttWorker>();

await builder.Build().RunAsync();
