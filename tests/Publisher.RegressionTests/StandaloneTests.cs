using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.RegressionTests;

public sealed class StandaloneTests
{
    private static T Ok<T>(Fin<T> value) => value.Match(Succ: x => x, Fail: e => throw new Exception(e.ToString()));
    private static readonly string A = new('a', 40);
    private static readonly string B = new('b', 40);
    private static StandaloneInstallationPlan Plan()
    {
        var repository = Ok(RepositoryReference.Transform(new("example/composition")));
        var tag = Ok(PublicationTag.Transform(new("v0.1")));
        var version = Ok(ResolvedPublicationTag.Transform(new(repository, tag, [new("v0.1", A, null)])));
        var topology = new AppHostObservation([
            new("a-service", "services/a/A.Hosting.csproj", "/healthz", [], []),
            new("b-product", "products/b/B.Hosting.csproj", "/healthz", ["a-service"], [])]);
        var observed = new VerifiedCompositionObservation(A, A, topology,
            [new("services/a", "example/a", A, A, true), new("products/b", "example/b", B, B, true)],
            [new("services/a", "v0.1", A, A), new("products/b", "v0.2", B, B)]);
        var composition = Ok(VersionedComposition.Transform(new(version, observed)));
        return Ok(StandaloneInstallationPlan.Transform(new(composition, DeploymentEnvironment.Staging,
            Ok(WindowsInstallDirectory.Transform(new(@"D:\Serviu\Publishing"))),
            Ok(LaboratoryPort.Transform(new(45100))))));
    }

    private static StandaloneTargetObservation Observation(StandaloneInstallationPlan.Target target,
        bool site, bool directory, string? physicalPath = null, InstalledVersionObservation? manifest = null) =>
        new(target.SiteName, site, directory, physicalPath ?? target.Destination.Value,
            target.Pool.Value, true, true, true, false, false, true,
            manifest, null,
            SiteAutoStart: site && directory, PoolAutoStart: site && directory,
            SiteStarted: site && directory, PoolStarted: site && directory,
            PoolConfigurationMatches: site && directory);

    [Fact]
    public void Profile_free_targets_derive_repository_names_and_directories()
    {
        var targets = Plan().Targets.ToArray();
        Assert.Equal(new[] { "a", "b" }, targets.Select(t => t.SiteName));
        Assert.Equal(new[] { @"D:\Serviu\Publishing\a", @"D:\Serviu\Publishing\b" },
            targets.Select(t => t.Destination.Value));
        Assert.Equal("http://127.0.0.1:45100/healthz", targets[0].HealthAddress.AbsoluteUri);
        Assert.Equal(Plan(), Plan());
    }

    [Fact]
    public void Four_cases_are_distinct_and_false_coincidences_never_adopt()
    {
        var target = Plan().Targets.First();
        Assert.Equal(StandaloneCoincidenceKind.CreationCandidate,
            StandaloneCoincidence.Classify(Plan(), target, Observation(target, false, false)).Kind);
        Assert.Equal(StandaloneCoincidenceKind.MissingIisSite,
            StandaloneCoincidence.Classify(Plan(), target, Observation(target, false, true)).Kind);
        Assert.Equal(StandaloneCoincidenceKind.MissingDeploymentDirectory,
            StandaloneCoincidence.Classify(Plan(), target, Observation(target, true, false)).Kind);
        var installed = new InstalledVersionObservation(1, target.Owner.Source.Repository.Value,
            "v0.1", A, "example/composition", "v0.1", true, new string('c', 32));
        Assert.Equal(StandaloneCoincidenceKind.ExistingInstallationCandidate,
            StandaloneCoincidence.Classify(Plan(), target, Observation(target, true, true, manifest: installed)).Kind);
        Assert.Equal(StandaloneCoincidenceKind.FalseCoincidence,
            StandaloneCoincidence.Classify(Plan(), target, Observation(target, true, true, physicalPath: @"D:\Other", manifest: installed)).Kind);
        Assert.Equal(StandaloneCoincidenceKind.FalseCoincidence,
            StandaloneCoincidence.Classify(Plan(), target, Observation(target, true, true)).Kind);
        Assert.Equal(StandaloneCoincidenceKind.FalseCoincidence,
            StandaloneCoincidence.Classify(Plan(), target, Observation(target, true, true,
                manifest: installed with { Repository = "example/unrelated" })).Kind);
        Assert.Equal(StandaloneCoincidenceKind.FalseCoincidence,
            StandaloneCoincidence.Classify(Plan(), target, Observation(target, true, true,
                manifest: installed with { InstallationVerified = false })).Kind);
        foreach (var falseManifest in new[]
        {
            installed with { Version = "v0.3" },
            installed with { Commit = B },
            installed with { Composition = "example/other" },
            installed with { CompositionTag = "v0.2" },
            installed with { AttemptId = null },
            installed with { AttemptId = "invalid" }
        })
            Assert.Equal(StandaloneCoincidenceKind.FalseCoincidence,
                StandaloneCoincidence.Classify(Plan(), target,
                    Observation(target, true, true, manifest: falseManifest)).Kind);
    }


    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    public void Creation_requires_no_pool_listener_or_linked_path_conflicts(
        bool poolConflict, bool portAvailable, bool linked)
    {
        var target = Plan().Targets.First();
        var observation = Observation(target, false, false) with
        {
            PoolNameConflict = poolConflict,
            PortAvailable = portAvailable,
            Linked = linked
        };
        Assert.Equal(StandaloneCoincidenceKind.FalseCoincidence,
            StandaloneCoincidence.Classify(Plan(), target, observation).Kind);
    }

    [Fact]
    public void Existing_installation_requires_expected_bindings_and_manifest_schema()
    {
        var target = Plan().Targets.First();
        var manifest = new InstalledVersionObservation(1, target.Owner.Source.Repository.Value,
            target.Owner.Tag.Value, target.Owner.Source.Commit.Value,
            "example/composition", "v0.1", true, new string('c', 32));
        var observation = Observation(target, true, true, manifest: manifest);
        Assert.Equal(StandaloneCoincidenceKind.FalseCoincidence,
            StandaloneCoincidence.Classify(Plan(), target, observation with { BindingMatches = false }).Kind);
        Assert.Equal(StandaloneCoincidenceKind.FalseCoincidence,
            StandaloneCoincidence.Classify(Plan(), target, observation with { SiteAutoStart = false }).Kind);
        Assert.Equal(StandaloneCoincidenceKind.FalseCoincidence,
            StandaloneCoincidence.Classify(Plan(), target, observation with { PoolAutoStart = false }).Kind);
        Assert.Equal(StandaloneCoincidenceKind.FalseCoincidence,
            StandaloneCoincidence.Classify(Plan(), target, observation with { PoolConfigurationMatches = false }).Kind);
        Assert.Equal(StandaloneCoincidenceKind.FalseCoincidence,
            StandaloneCoincidence.Classify(Plan(), target, observation with
            {
                InstalledVersion = manifest with { SchemaVersion = 99 }
            }).Kind);
        Assert.Equal(StandaloneCoincidenceKind.FalseCoincidence,
            StandaloneCoincidence.Classify(Plan(), target, observation with { ManifestError = "invalid JSON" }).Kind);
    }

    [Fact]
    public void Standalone_resources_are_embedded_for_windows_distribution()
    {
        var resources = typeof(Publisher.Grounding.StandaloneIisInspector)
            .Assembly.GetManifestResourceNames();
        Assert.Contains("Publisher.Grounding.ObserveStandaloneIis.ps1", resources);
        Assert.Contains("Publisher.Grounding.ProvisionStandaloneIis.ps1", resources);
        Assert.Contains("Publisher.Grounding.FinalizeStandaloneIis.ps1", resources);
    }

    [Theory]
    [InlineData("ObserveStandaloneIis")]
    [InlineData("ProvisionStandaloneIis")]
    [InlineData("FinalizeStandaloneIis")]
    public void IIS_scripts_only_use_path_APIs_available_in_Windows_PowerShell_5_1(string scriptName)
    {
        var assembly = typeof(Publisher.Grounding.StandaloneIisInspector).Assembly;
        using var resource = assembly.GetManifestResourceStream($"Publisher.Grounding.{scriptName}.ps1");
        Assert.NotNull(resource);
        using var reader = new StreamReader(resource);
        Assert.DoesNotContain("IsPathFullyQualified", reader.ReadToEnd());
    }

    [Fact]
    public void IIS_provisioner_does_not_depend_on_PowerShell_Security_module_for_ACLs()
    {
        var assembly = typeof(Publisher.Grounding.StandaloneIisInspector).Assembly;
        using var resource = assembly.GetManifestResourceStream(
            "Publisher.Grounding.ProvisionStandaloneIis.ps1");
        Assert.NotNull(resource);
        using var reader = new StreamReader(resource);
        var script = reader.ReadToEnd();
        Assert.DoesNotContain("Get-Acl -LiteralPath", script);
        Assert.DoesNotContain("Set-Acl -LiteralPath", script);
        Assert.Contains("[IO.Directory]::GetAccessControl", script);
        Assert.Contains("[IO.Directory]::SetAccessControl", script);
        Assert.Contains("The dedicated IIS application pool read ACL was not persisted.", script);
    }

    [Fact]
    public void Incomplete_or_duplicate_observation_is_not_accepted()
    {
        var plan = Plan();
        var first = plan.Targets.First();
        var item = Observation(first, false, false);
        Assert.True(StandaloneCoincidence.Transform(new(plan,
            new StandaloneIisObservation([item], true, true, true))).IsFail);
        Assert.True(StandaloneCoincidence.Transform(new(plan,
            new StandaloneIisObservation([item, item], true, true, true))).IsFail);
        var complete = new StandaloneIisObservation(
            plan.Targets.Select(t => Observation(t, false, false)).ToImmutableArray(), true, true, true);
        Assert.True(StandaloneCoincidence.Transform(new(plan, complete)).IsSucc);
    }
}
