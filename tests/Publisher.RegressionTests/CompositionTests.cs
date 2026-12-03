using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Compositions;
using Publisher.Work.Compositions.Features;

namespace Publisher.RegressionTests;

public sealed class CompositionTests
{
    private static T Success<T>(Fin<T> value) => value.Match(Succ: v => v, Fail: e => throw new InvalidOperationException(e.ToString()));

    private static AppHostObservation Topology(params ApplicationDeclaration[] applications) => new([.. applications]);
    private static ApplicationDeclaration App(string name, params string[] dependencies) =>
        new(name, "apps/" + name + ".csproj", "/healthz", [.. dependencies], []);

    [Fact]
    public void Topology_is_deterministic_and_semantically_equal_independent_of_input_order()
    {
        var a = Success(CompositionTopology.Transform(new(Topology(App("product", "account"), App("account", "identity"), App("identity")))));
        var b = Success(CompositionTopology.Transform(new(Topology(App("identity"), App("account", "identity"), App("product", "account")))));
        Assert.Equal(new[] { "identity", "account", "product" }, a.StartupOrder.Select(x => x.Value).ToArray());
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void Rejects_cycles_duplicate_resources_and_missing_dependencies()
    {
        foreach (var observation in new[] {
            Topology(App("a", "b"), App("b", "a")),
            Topology(App("a"), App("a")),
            Topology(App("a", "missing")),
            Topology() })
            Assert.True(CompositionTopology.Transform(new(observation)).Match(Succ: _ => false, Fail: _ => true));
    }

    [Fact]
    public void Static_inspection_preserves_actual_project_paths_health_and_waits()
    {
        var root = Directory.CreateTempSubdirectory("publisher-apphost-");
        try
        {
            CreateFixture(root.FullName);
            var runtime = new CompositionAlgebra(new AppHostInspector().Inspect);
            var source = Success(LocalSourceDirectory.Transform(new(root.FullName)));
            var topology = Success(DiscoverComposition.Get(new(source)).Run(runtime)).Topology;
            Assert.Equal(4, topology.Applications.Count());
            var identity = Assert.Single(topology.Applications, x => x.Resource.Value == "identity-hosting");
            Assert.Equal("services/Identity.Hosting.csproj", identity.Project.Value);
            Assert.Equal("/readyz", identity.Health.Value);
            Assert.Equal("Serviu", Assert.Single(identity.InfrastructureWaits).Value);
            var product = Assert.Single(topology.Applications, x => x.Resource.Value == "landing-hosting");
            Assert.Equal(3, product.ApplicationWaits.Count());
            Assert.Equal("landing-hosting", topology.StartupOrder.Last().Value);
            File.Copy(Path.Combine(root.FullName, "AppHost", "AppHost.csproj"), Path.Combine(root.FullName, "Second.csproj"));
            Assert.True(DiscoverComposition.Get(new(source)).Run(runtime).Match(Succ: _ => false, Fail: _ => true));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void Static_inspection_rejects_dynamic_app_registration()
    {
        var root = Directory.CreateTempSubdirectory("publisher-apphost-");
        try
        {
            CreateFixture(root.FullName);
            var path = Path.Combine(root.FullName, "AppHost", "AppHost.cs");
            File.WriteAllText(path, File.ReadAllText(path).Replace("builder.AddProject<Landing_Hosting>", "if (true) builder.AddProject<Landing_Hosting>"));
            var runtime = new CompositionAlgebra(new AppHostInspector().Inspect);
            var source = Success(LocalSourceDirectory.Transform(new(root.FullName)));
            Assert.True(DiscoverComposition.Get(new(source)).Run(runtime).Match(Succ: _ => false, Fail: _ => true));
        }
        finally { root.Delete(recursive: true); }
    }

    private static void CreateFixture(string root)
    {
        foreach (var dir in new[] { "AppHost", "services", "products" }) Directory.CreateDirectory(Path.Combine(root, dir));
        foreach (var path in new[] { "services/Identity.Hosting.csproj", "services/Account.Hosting.csproj", "services/Folder.Hosting.csproj", "products/Landing.Hosting.csproj" })
            File.WriteAllText(Path.Combine(root, path), "<Project Sdk=\"Microsoft.NET.Sdk.Web\" />");
        File.WriteAllText(Path.Combine(root, "AppHost", "AppHost.csproj"), """
            <Project Sdk="Aspire.AppHost.Sdk/13.6.5">
              <ItemGroup>
                <ProjectReference Include="../services/Identity.Hosting.csproj" />
                <ProjectReference Include="../services/Account.Hosting.csproj" />
                <ProjectReference Include="../services/Folder.Hosting.csproj" />
                <ProjectReference Include="../products/Landing.Hosting.csproj" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(root, "AppHost", "AppHost.cs"), """
            using Projects;
            var builder = DistributedApplication.CreateBuilder(args);
            if (true) throw new Exception("This AppHost must never execute during inspection.");
            var sql = builder.AddSqlServer("SqlServer").WithImageTag("fixture");
            var db = sql.AddDatabase("Serviu", databaseName: "Serviu");
            var identity = builder.AddProject<Identity_Hosting>("identity-hosting").WithReference(db).WaitFor(db).WithHttpHealthCheck("/readyz");
            var account = builder.AddProject<Account_Hosting>("account-hosting").WithReference(db).WaitFor(identity).WithHttpHealthCheck("/readyz");
            var folder = builder.AddProject<Folder_Hosting>("folder-hosting").WaitFor(db).WithHttpHealthCheck("/healthz");
            builder.AddProject<Landing_Hosting>("landing-hosting").WithReference(account).WaitFor(identity).WaitFor(account).WaitFor(folder).WithHttpHealthCheck("/healthz");
            builder.Build().Run();
            """);
    }
}
