var builder = DistributedApplication.CreateBuilder(args);

var mqtt = builder.AddMosquitto("mqtt");

builder.AddDotnetProject("worker", "../CommunityToolkit.Aspire.MQTTnet.Worker/CommunityToolkit.Aspire.MQTTnet.Worker.csproj")
    .WithReference(mqtt)
    .WaitFor(mqtt);

builder.Build().Run();
