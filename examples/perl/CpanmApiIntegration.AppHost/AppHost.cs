var builder = DistributedApplication.CreateBuilder(args);

var perlApi = builder.AddMojoliciousApp("perl-api", ".", "../scripts/API.pl")
    .WithCpanMinus()
    .WithPackage("Mojolicious::Lite", force: true, skipTest: true)
    .WithLocalLib("local");

builder.AddPerlScript("perl-driver", "../scripts", "driver.pl")
    .WithEnvironment("API_URL", perlApi.GetEndpoint("http"))
    .WithReference(perlApi)
    .WaitFor(perlApi);

builder.Build().Run();
