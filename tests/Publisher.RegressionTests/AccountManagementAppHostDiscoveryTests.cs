using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Xunit;

namespace Publisher.RegressionTests;

public sealed class AccountManagementAppHostDiscoveryTests
{
    [Fact]
    public void Recognizes_equivalent_conditional_SQL_without_executing_AppHost()
    {
        var root = Directory.CreateTempSubdirectory("publisher-apphost-conditional-");
        try
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, "AppHost"));
            Directory.CreateDirectory(Path.Combine(root.FullName, "services", "identity"));
            File.WriteAllText(Path.Combine(root.FullName, "services", "identity", "Identities.Hosting.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk.Web\"/>");
            File.WriteAllText(Path.Combine(root.FullName, "AppHost", "AppHost.csproj"),
                """
                <Project Sdk="Aspire.AppHost.Sdk/13.6.5">
                    <ItemGroup>
                        <ProjectReference Include="../services/identity/Identities.Hosting.csproj" />
                    </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(root.FullName, "AppHost", "AppHost.cs"),
                """
                using Projects;
                var builder = DistributedApplication.CreateBuilder(args);
                var persistentSql = builder.Configuration.GetValue<bool>("AccountManagement:PersistentSql");
                if (persistentSql && !builder.Environment.IsDevelopment())
                    throw new InvalidOperationException();
                var sql = persistentSql
                    ? builder.AddSqlServer("SqlServer").WithImageTag("2022").WithDataVolume("fixture").WithLifetime(ContainerLifetime.Persistent)
                    : builder.AddSqlServer("SqlServer").WithImageTag("2022");
                var serviu = sql.AddDatabase("Serviu", databaseName: "Serviu");
                var smtpPort = builder.Configuration["smtpPort"];
                var identities = builder.AddProject<Identities_Hosting>("identities-hosting")
                    .WithHttpEndpoint(name: "http")
                    .WithReference(serviu, connectionName: "Database")
                    .WaitFor(serviu)
                    .WithHttpHealthCheck("/readyz");
                builder.Build().Run();
                """);
            var observation = new AppHostInspector().Inspect(
                Require(LocalSourceDirectory.Transform(new(root.FullName)))).Run();
            var app = Assert.Single(observation.Applications);
            Assert.Equal("identities-hosting", app.Resource);
            Assert.Equal("/readyz", app.Health);
            Assert.Contains("Serviu", app.InfrastructureWaits);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void Rejects_conditional_SQL_with_different_resource_names()
    {
        var root = Directory.CreateTempSubdirectory("publisher-apphost-sql-drift-");
        try
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, "AppHost"));
            Directory.CreateDirectory(Path.Combine(root.FullName, "services", "identity"));
            File.WriteAllText(Path.Combine(root.FullName, "services", "identity", "Identities.Hosting.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk.Web\"/>");
            File.WriteAllText(Path.Combine(root.FullName, "AppHost", "AppHost.csproj"),
                """
                <Project Sdk="Aspire.AppHost.Sdk/13.6.5">
                    <ItemGroup>
                        <ProjectReference Include="../services/identity/Identities.Hosting.csproj" />
                    </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(root.FullName, "AppHost", "AppHost.cs"),
                """
                using Projects;
                var builder = DistributedApplication.CreateBuilder(args);
                var sql = builder.Configuration.GetValue<bool>("Persistent")
                    ? builder.AddSqlServer("SqlServer")
                    : builder.AddSqlServer("DifferentSqlServer");
                var serviu = sql.AddDatabase("Serviu");
                builder.AddProject<Identities_Hosting>("identities-hosting")
                    .WaitFor(serviu).WithHttpHealthCheck("/readyz");
                builder.Build().Run();
                """);
            Assert.ThrowsAny<Exception>(() => new AppHostInspector().Inspect(
                Require(LocalSourceDirectory.Transform(new(root.FullName)))).Run());
        }
        finally { root.Delete(recursive: true); }
    }

    private static T Require<T>(LanguageExt.Fin<T> value) =>
        value.Match(Succ: v => v, Fail: e => throw new InvalidOperationException(e.ToString()));
}
