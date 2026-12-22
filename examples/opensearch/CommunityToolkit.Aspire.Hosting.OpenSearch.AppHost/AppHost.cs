var builder = DistributedApplication.CreateBuilder(args);

builder.AddOpenSearch("opensearch")
    .WithDataVolume();

builder.Build().Run();
