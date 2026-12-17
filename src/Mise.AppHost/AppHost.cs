// Local development composition (ARCH-045): Postgres, the mock OIDC provider, and the all-in-one server.
var builder = DistributedApplication.CreateBuilder(args);

var postgres = builder.AddPostgres("postgres").WithDataVolume("mise-dev-pg");
var db = postgres.AddDatabase("mise");

var oidc = builder.AddContainer("oidc", "ghcr.io/navikt/mock-oauth2-server", "8.1.0")
    .WithHttpEndpoint(port: 8090, targetPort: 8080, name: "http")
    .WithBindMount("../../deploy/mock-oidc.json", "/config/mock-oidc.json", isReadOnly: true)
    .WithEnvironment("JSON_CONFIG_PATH", "/config/mock-oidc.json");

var server = builder.AddDotnetProject("mise", "../Mise.Server/Mise.Server.csproj")
    .WithReference(db)
    .WaitFor(db)
    .WaitFor(oidc)
    .WithEnvironment("Auth__Authority", "http://localhost:8090/mise")
    .WithEnvironment("Auth__RequireHttpsMetadata", "false");

server.WithEnvironment(ctx => ctx.EnvironmentVariables["Api__BaseUrl"] = server.GetEndpoint("http"));

builder.Build().Run();
