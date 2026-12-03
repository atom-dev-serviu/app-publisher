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
    private static VerifiedCompositionObservation CompositionEvidence()
    {
        var topology = new AppHostObservation([
            new("service-a", "services/a/src/A.Hosting.csproj", "/readyz", [], []),
            new("product-b", "products/b/src/B.Hosting.csproj", "/healthz", ["service-a"], [])]);
        var observation = new VerifiedCompositionObservation(A, A, topology,
            [new("services/a", "example/a", A, A, true), new("products/b", "example/b", B, B, true)],
            [new("services/a", "v0.1", A, A), new("products/b", "v0.2", B, B)]);
        return observation;
    }

    private static ResolvedPublicationTag Version() => Success(ResolvedPublicationTag.Transform(new(
        Success(RepositoryReference.Transform(new("example/composition"))),
        Success(PublicationTag.Transform(new("v0.1"))), [new("v0.1", A, null)])));

    private static VersionedComposition Composition() => Success(VersionedComposition.Transform(new(Version(), CompositionEvidence())));

    private static DeploymentBinding Binding(string resource, string path, string url) =>
        Success(DeploymentBinding.Transform(new(Profile, DeploymentEnvironment.Staging,
            Success(ApplicationResourceReference.Transform(new(resource))),
            Success(IisApplicationReference.Transform(new("Example", path))),
            Success(ApplicationBaseAddress.Transform(new(url))),
            Success(WindowsInstallDirectory.Transform(new(resource == "service-a" ? @"C:\Apps\A" : resource == "product-b" ? @"C:\Apps\B" : @"C:\Apps\Extra"))),
            Success(IisApplicationPoolReference.Transform(new(resource == "service-a" ? "PoolA" : resource == "product-b" ? "PoolB" : "PoolExtra"))))));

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
    public void Host_preflight_requires_module_runtime_permissions_and_exact_target_coverage()
    {
        var c = Composition();
        var set = Success(DeploymentBindingSet.Transform(new(Profile, DeploymentEnvironment.Staging, c.Topology, Bindings())));
        var plan = Success(InitialInstallationCandidate.Transform(new(c, set, Observe())));
        var facts = new HostPrerequisiteObservation(true, true, true, true,
            [new("service-a", true, true, true, true), new("product-b", true, true, true, true)]);
        Assert.True(HostPrerequisites.Transform(new(plan, facts)).Match(Succ: _ => true, Fail: _ => false));
        foreach (var bad in new[] { facts with { IsElevated = false }, facts with { NetCoreRuntime10 = false },
            facts with { AspNetCoreRuntime10 = false }, facts with { AspNetCoreModuleRegistered = false },
            facts with { Targets = facts.Targets.RemoveAt(0) },
            facts with { Targets = facts.Targets.SetItem(0, facts.Targets[0] with { PublisherDirectoryAccess = false }) },
            facts with { Targets = facts.Targets.SetItem(0, facts.Targets[0] with { Is64BitPool = false }) } })
            Assert.True(HostPrerequisites.Transform(new(plan, bad)).Match(Succ: _ => false, Fail: _ => true));
    }

    [Fact]
    public void Staged_installation_requires_unchanged_targets_artifacts_and_aggregate_capacity()
    {
        var c = Composition();
        var bindings = Success(DeploymentBindingSet.Transform(new(Profile, DeploymentEnvironment.Staging, c.Topology, Bindings())));
        var observation = Observe();
        var plan = Success(InitialInstallationCandidate.Transform(new(c, bindings, observation)));
        var workspace = Success(PreparationWorkspace.Transform(new(Version(), new SourceWorkspaceObservation(
            Guid.NewGuid(), Path.GetFullPath(Path.Combine(Path.GetTempPath(), "fixture")), CompositionEvidence()))));
        var digest = new string('a', 64);
        var artifacts = c.Topology.Applications.Select(a => new ArtifactObservation(a.Resource.Value,
            Path.Combine(workspace.Directory.Value, "artifacts", a.Resource.Value), "Staging",
            [new("web.config", digest, 100), new("Hosting.dll", digest, 100),
             new("Hosting.deps.json", digest, 100), new("Hosting.runtimeconfig.json", digest, 100)])).ToImmutableArray();
        var prepared = Success(PreparedComposition.Transform(new(workspace, DeploymentEnvironment.Staging,
            workspace.Composition.Topology.Applications.Select(a => Success(PreparedApplication.Transform(new(
                workspace, a, DeploymentEnvironment.Staging, artifacts.Single(f => f.Resource == a.Resource.Value))))).ToImmutableArray())));
        Assert.True(StagedInitialInstallation.Transform(new(plan, prepared, observation, artifacts)).Match(Succ: _ => true, Fail: _ => false));
        Assert.True(StagedInitialInstallation.Transform(new(plan, prepared, Observe(b: @"C:\Apps\Moved"), artifacts)).Match(Succ: _ => false, Fail: _ => true));
        Assert.True(StagedInitialInstallation.Transform(new(plan, prepared, observation, artifacts.RemoveAt(0))).Match(Succ: _ => false, Fail: _ => true));
        var changed = artifacts[0] with { Files = artifacts[0].Files.SetItem(0, artifacts[0].Files[0] with { Sha256 = new string('b', 64) }) };
        Assert.True(StagedInitialInstallation.Transform(new(plan, prepared, observation, artifacts.SetItem(0, changed))).Match(Succ: _ => false, Fail: _ => true));
        var low = observation with { Targets = observation.Targets.Select(t => t with { FreeBytes = 700 }).ToImmutableArray() };
        Assert.True(StagedInitialInstallation.Transform(new(plan, prepared, low, artifacts)).Match(Succ: _ => false, Fail: _ => true));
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
    public void Authorized_destinations_cannot_be_replaced_by_observed_iis_configuration()
    {
        var c = Composition();
        var bindings = Success(DeploymentBindingSet.Transform(new(Profile, DeploymentEnvironment.Staging, c.Topology, Bindings())));
        Assert.True(InitialInstallationCandidate.Transform(new(c, bindings, Observe(a: @"c:\apps\a")))
            .Match(Succ: _ => true, Fail: _ => false));
        Assert.True(InitialInstallationCandidate.Transform(new(c, bindings, Observe(a: @"D:\Other\Empty")))
            .Match(Succ: _ => false, Fail: e => e.ToString().Contains("authorized profile")));
        var observation = Observe();
        var changed = observation with { Targets = observation.Targets.SetItem(0, observation.Targets[0] with { ApplicationPool = "UnapprovedPool" }) };
        Assert.True(InitialInstallationCandidate.Transform(new(c, bindings, changed))
            .Match(Succ: _ => false, Fail: e => e.ToString().Contains("authorized profile")));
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
