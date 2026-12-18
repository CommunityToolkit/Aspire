var builder = DistributedApplication.CreateBuilder(args);

var db = builder.AddAzurePostgresFlexibleServer("pg")
    .WithPasswordAuthentication()
    .RunAsContainer()
    .AddDatabase("keycloakdb");

builder.AddKeycloak("kc").WithPostgres(db);

builder.Build().Run();
