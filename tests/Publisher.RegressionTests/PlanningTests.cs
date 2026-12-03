using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.RegressionTests;

public sealed class PlanningTests
{
    private static readonly string A = new('a', 40);
    private static readonly string B = new('b', 40);
    private static T Success<T>(Fin<T> result) => result.Match(Succ: v => v, Fail: e => throw new InvalidOperationException(e.ToString()));
    private static ProfileName Profile => Success(ProfileName.Transform(new("example")));
    private static VersionedComposition Composition()
    {
        var repository = Success(RepositoryReference.Transform(new("example/composition")));
        var tag = Success(PublicationTag.Transform(new("v0.1")));
        var version = Success(ResolvedPublicationTag.Transform(new(repository, tag, [new("v0.1", A, null)])));
        var topology = new AppHostObservation([
            new("service-a", "services/a/src/A.Hosting.csproj", "/readyz", [], []),
            new("product-b", "products/b/src/B.Hosting.csproj", "/healthz", ["service-a"], [])]);
        var observation = new VerifiedCompositionObservation(A, A, topology,
            [new("services/a", "example/a", A, A, true), new("products/b", "example/b", B, B, true)],
            [new("services/a", "v0.1", A, A), new("products/b", "v0.2", B, B)]);
        return Success(VersionedComposition.Transform(new(version, observation)));
    }

    private static DeploymentBinding Binding(string resource, string path, string url) =>
        Success(DeploymentBinding.Transform(new(Profile, DeploymentEnvironment.Staging,
            Success(ApplicationResourceReference.Transform(new(resource))),
            Success(IisApplicationReference.Transform(new("Example", path))),
            Success(ApplicationBaseAddress.Transform(new(url))))));

    private static ImmutableArray<DeploymentBinding> Bindings() =>
        [Binding("service-a", "/a", "http://localhost/a"), Binding("product-b", "/b", "http://localhost/b")];

    private static IisEnvironmentObservation Observe(string a = @"C:\Apps\A", string b = @"C:\Apps\B",
        bool empty = true, bool shared = false, bool linked = false, bool foreign = false)
    {
        var dirs = ImmutableArray.CreateBuilder<IisVirtualDirectoryObservation>();
        dirs.Add(new("Example/a/", a));
        dirs.Add(new("Example/b/", b));
        if (foreign) dirs.Add(new("Other/", a + @"\foreign"));
        return new(true,
            [new("service-a", "Example/a", "Example/a/", a, "PoolA", true, empty, linked, 1000,
                shared ? ["Example/a", "Other/"] : ["Example/a"]),
             new("product-b", "Example/b", "Example/b/", b, "PoolB", true, true, false, 1000, ["Example/b"])],
            dirs.ToImmutable());
    }

    [Fact]
    public void Initial_plan_preserves_order_and_application_relative_health_urls()
    {
        var c = Composition();
        var bindings = Success(DeploymentBindingSet.Transform(new(Profile, DeploymentEnvironment.Staging, c.Topology, Bindings())));
        var plan = Success(InitialInstallationCandidate.Transform(new(c, bindings, Observe())));
        Assert.Equal(new[] { "service-a", "product-b" }, plan.Applications.Select(a => a.Application.Resource.Value).ToArray());
        Assert.Equal("http://localhost/a/readyz", plan.Applications.First().HealthAddress.AbsoluteUri);
    }

    [Fact]
    public void Missing_and_extra_bindings_reject_before_environment_inspection()
    {
        var c = Composition();
        var bindings = Bindings();
        foreach (var bad in new[] { bindings.RemoveAt(0), bindings.Add(Binding("extra", "/extra", "http://localhost/extra")) })
            Assert.True(DeploymentBindingSet.Transform(new(Profile, DeploymentEnvironment.Staging, c.Topology, bad))
                .Match(Succ: _ => false, Fail: _ => true));
    }

    [Fact]
    public void Nonempty_linked_overlapping_and_shared_targets_are_rejected()
    {
        var c = Composition();
        var bindings = Success(DeploymentBindingSet.Transform(new(Profile, DeploymentEnvironment.Staging, c.Topology, Bindings())));
        foreach (var observation in new[] { Observe(empty: false), Observe(shared: true), Observe(linked: true),
            Observe(b: @"c:\apps\a\nested"), Observe(b: @"c:\apps\a"), Observe(foreign: true), Observe(a: @"C:\") })
            Assert.True(InitialInstallationCandidate.Transform(new(c, bindings, observation)).Match(Succ: _ => false, Fail: _ => true));
    }
}
