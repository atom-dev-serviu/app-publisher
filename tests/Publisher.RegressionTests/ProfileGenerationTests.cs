using System.Collections.Immutable;
using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Profiles;
using Publisher.Work.Profiles.Features;
using Publisher.Work.Sources;

namespace Publisher.RegressionTests;

public sealed class ProfileGenerationTests
{
    private static readonly string Sha = new('a', 40);
    private static T Success<T>(Fin<T> value) => value.Match(Succ: v => v, Fail: e => throw new InvalidOperationException(e.ToString()));
    private static ProfileName Name => Success(ProfileName.Transform(new("demo")));
    private static RepositoryReference Repository => Success(RepositoryReference.Transform(new("example/composition")));
    private static PublicationTag Tag => Success(PublicationTag.Transform(new("v0.1")));
    private static VerifiedCompositionObservation Evidence => new(Sha, Sha,
        new AppHostObservation([new("app-a", "services/a/A.Hosting.csproj", "/healthz", [], []),
            new("app-b", "products/b/B.Hosting.csproj", "/healthz", ["app-a"], [])]),
        [new("services/a", "example/a", Sha, Sha, true), new("products/b", "example/b", Sha, Sha, true)],
        [new("services/a", "v0.1", Sha, Sha), new("products/b", "v0.1", Sha, Sha)]);
    private static VersionedComposition Composition => Success(VersionedComposition.Transform(new(
        Success(ResolvedPublicationTag.Transform(new(Repository, Tag, [new("v0.1", Sha, null)]))), Evidence)));

    private static EnvironmentGenerationInput Prod() => new("Production",
        new(@"D:\Apps", "{profile}-{resource}", "{resource}-pool", "/", "https://{resource}.example.invalid:443"),
        new() { ["app-b"] = new(@"E:\Portal", "Portal Site", "PortalPool", "/portal", "https://portal.example.invalid/portal") });
    private static EnvironmentGenerationInput Stage() => new("Staging",
        new(@"C:\QA", "{environment}-{resource}", "{environment}-{resource}", "/", "http://{resource}.qa.example.invalid:8080"), null);

    [Fact]
    public void Defaults_and_overrides_materialize_distinct_https_hosts_and_independent_environments()
    {
        var plan = Success(GeneratedProfile.Transform(new(Name, Composition, new([Prod(), Stage()]))));
        var equivalent = Success(GeneratedProfile.Transform(new(Name, Composition, new([Stage(), Prod()]))));
        Assert.Equal(plan, equivalent);
        Assert.Equal(plan.GetHashCode(), equivalent.GetHashCode());
        var prod = plan.Environments.Single(e => e.Environment == DeploymentEnvironment.Production);
        var a = prod.Bindings.Single(b => b.Resource.Value == "app-a");
        var b = prod.Bindings.Single(b => b.Resource.Value == "app-b");
        Assert.Equal(@"D:\Apps\app-a", a.Destination.Value);
        Assert.Equal("https://app-a.example.invalid/", a.Address.Value);
        Assert.Equal("demo-app-a", a.Application.SiteName);
        Assert.Equal(@"E:\Portal", b.Destination.Value);
        Assert.Equal("PortalPool", b.Pool.Value);
        Assert.Equal("https://portal.example.invalid/portal/", b.Address.Value);
        Assert.Equal("/portal", b.Application.VirtualPath);
        Assert.Equal(443, new Uri(a.Address.Value).Port);
        Assert.Equal(443, new Uri(b.Address.Value).Port);
        Assert.Equal(@"C:\QA\app-b", plan.Environments.Single(e => e.Environment == DeploymentEnvironment.Staging)
            .Bindings.Single(b => b.Resource.Value == "app-b").Destination.Value);
    }

    [Fact]
    public void Rejects_unconfigured_duplicate_unknown_and_conflicting_values()
    {
        var prod = Prod();
        foreach (var config in new ProfileGenerationInput[] {
            new([]), new([prod, prod]),
            new([prod with { Overrides = new() { ["unknown"] = new(null, null, null, null, null) } }]),
            new([prod with { Defaults = prod.Defaults! with { BaseAddressPattern = "https://{missing}.example.invalid" } }]),
            new([prod with { Overrides = new() { ["app-b"] = new(@"D:\Apps\app-a\child", null, null, null, null) } }]),
            new([prod with { Overrides = new() { ["app-b"] = new(null, null, null, null, "https://user:pass@example.invalid") } }]),
            new([prod with { Defaults = null, Overrides = null }]) })
            Assert.True(GeneratedProfile.Transform(new(Name, Composition, config)).Match(Succ: _ => false, Fail: _ => true));
    }

    [Fact]
    public void Preview_does_not_register_and_apply_is_atomic_create_only()
    {
        var root = Directory.CreateTempSubdirectory("publisher-generated-");
        try
        {
            var source = new ProfileGenerationAlgebra(new SourceDiscoveryAlgebra(
                _ => IO.lift(() => ImmutableArray.Create(new RemoteTagObservation("v0.1", Sha, null))),
                _ => IO.lift(() => Evidence)));
            var registry = new FileProfileRegistry(root.FullName);
            var plan = Success(GenerateProfile.Get(new(Name, Repository, Tag, new([Prod()]))).Run(source)).Profile;
            Assert.Empty(root.EnumerateFileSystemInfos());
            Success(RegisterGeneratedProfile.Get(new(plan)).Run(registry.CreateGenerationAlgebra()));
            var loaded = Success(GetProfile.Get(new(Name)).Run(registry.CreateAlgebra())).Profile;
            Assert.Equal(plan.Profile, loaded);
            var directory = Path.Combine(root.FullName, "profile-demo");
            Assert.False(File.Exists(Path.Combine(directory, "staging.json")));
            var runtime = new FileBindingRegistry(root.FullName).CreateAlgebra(registry.CreateAlgebra());
            var persisted = Success(ListBindings.Get(new(Name, DeploymentEnvironment.Production)).Run(runtime)).Bindings;
            Assert.Equal(plan.Environments.Single().Bindings.ToArray(), persisted.ToArray());
            Assert.True(RegisterGeneratedProfile.Get(new(plan)).Run(registry.CreateGenerationAlgebra()).Match(Succ: _ => false, Fail: _ => true));
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData("{\"environments\":[],\"secret\":\"example\"}")]
    [InlineData("{\"environments\":[],\"environments\":[]}")]
    [InlineData("{\"environments\":[{\"environment\":\"Production\",\"defaults\":{\"token\":\"example\"}}]}")]
    public void Input_reader_rejects_unknown_and_duplicate_properties(string json)
    {
        var file = Path.GetTempFileName();
        try { File.WriteAllText(file, json); Assert.ThrowsAny<Exception>(() => ProfileGenerationFile.Read(file)); }
        finally { File.Delete(file); }
    }
}
