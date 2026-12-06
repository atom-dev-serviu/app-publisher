using System.Collections.Immutable;
using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Sources;
using Publisher.Work.Laboratory;
using Publisher.Work.Laboratory.Features;
using Publisher.Work.Profiles;

namespace Publisher.RegressionTests;

[Collection("Disposable IIS fixtures")]
public sealed class LaboratoryTests
{
    private static T Success<T>(Fin<T> result) => result.Match(Succ: v => v, Fail: e => throw new InvalidOperationException(e.ToString()));
    private static Profile Profile => Success(Profile.Transform(new(Success(ProfileName.Transform(new("demo"))),
        Success(RepositoryReference.Transform(new("example/composition"))), [DeploymentEnvironment.Staging])));
    private static AppHostObservation Observation => new([
        new("product-b", "products/b/B.Hosting.csproj", "/healthz", ["service-a"], []),
        new("service-a", "services/a/A.Hosting.csproj", "/readyz", [], [])]);
    private static readonly string Sha = new('a', 40);
    private static PublicationTag Tag => Success(PublicationTag.Transform(new("v0.1")));
    private static VerifiedCompositionObservation SourceEvidence => new(Sha, Sha, Observation,
        [new("services/a", "example/a", Sha, Sha, true), new("products/b", "example/b", Sha, Sha, true)],
        [new("services/a", "v0.1", Sha, Sha), new("products/b", "v0.1", Sha, Sha)]);
    private static VersionedComposition Composition => Success(VersionedComposition.Transform(new(
        Success(ResolvedPublicationTag.Transform(new(Profile.Repository, Tag, [new("v0.1", Sha, null)]))), SourceEvidence)));
    private static SourceDiscoveryAlgebra Source() => new(_ => IO.lift(() => ImmutableArray.Create(new RemoteTagObservation("v0.1", Sha, null))),
        _ => IO.lift(() => SourceEvidence));
    private static WindowsInstallDirectory Root => Success(WindowsInstallDirectory.Transform(new(@"C:\inetpub\app-publisher-demo")));
    private static LaboratoryProfilePlan Plan => Success(LaboratoryProfilePlan.Transform(new(Profile, Composition, Root,
        Success(LaboratoryPort.Transform(new(5100))))));

    [Fact]
    public void Layout_derives_complete_distinct_loopback_bindings_in_stable_order()
    {
        var plan = Plan;
        Assert.Equal(2, plan.Targets.Count());
        Assert.Equal("product-b", plan.Targets.First().Application.Resource.Value);
        Assert.Equal("http://127.0.0.1:5100/", plan.Targets.First().Binding.Address.Value);
        Assert.Equal("http://127.0.0.1:5101/readyz", plan.Targets.Last().HealthAddress.AbsoluteUri);
        Assert.Equal(@"C:\inetpub\app-publisher-demo\app-service-a", plan.Targets.Last().Destination.Value);
        Assert.All(plan.Targets, t =>
        {
            Assert.Equal(DeploymentEnvironment.Staging, t.Binding.Environment);
            Assert.Equal(t.Destination, t.Binding.Destination);
            Assert.Equal(t.Pool, t.Binding.Pool);
            Assert.Equal(t.Binding.Application.SiteName, t.Pool.Value);
            Assert.Equal(t.Application.Resource.Value == "service-a" ? "a" : "b", t.Binding.Application.SiteName);
        });
        Assert.Equal(plan, Plan);
        Assert.Equal(plan.GetHashCode(), Plan.GetHashCode());
    }

    [Fact]
    public void Laboratory_names_are_derived_from_verified_participant_repositories_not_profiles()
    {
        var plan = Plan;
        Assert.Equal(new[] { "b", "a" }, plan.Targets.Select(t => t.Binding.Application.SiteName));
        Assert.Equal(new[] { "b", "a" }, plan.Targets.Select(t => t.Pool.Value));
        Assert.All(plan.Targets, t => Assert.DoesNotContain("demo", t.Binding.Application.SiteName));
    }

    [Fact]
    public void Laboratory_rejects_multiple_applications_owned_by_one_repository()
    {
        var topology = new AppHostObservation([
            new("service-a", "services/a/A.Hosting.csproj", "/readyz", [], []),
            new("service-b", "services/a/B.Hosting.csproj", "/healthz", [], [])
        ]);
        var source = new VerifiedCompositionObservation(Sha, Sha, topology,
            [new("services/a", "example/a", Sha, Sha, true)],
            [new("services/a", "v0.1", Sha, Sha)]);
        var composition = Success(VersionedComposition.Transform(new(
            Success(ResolvedPublicationTag.Transform(new(Profile.Repository, Tag, [new("v0.1", Sha, null)]))), source)));
        var result = LaboratoryProfilePlan.Transform(new(Profile, composition, Root,
            Success(LaboratoryPort.Transform(new(5100)))));
        Assert.True(result.IsFail);
        Assert.Contains("duplicate IIS name", result.Match(Succ: _ => "", Fail: e => e.ToString()));
    }

    [Fact]
    public void Laboratory_rejects_same_short_repository_name_from_different_owners()
    {
        var source = new VerifiedCompositionObservation(Sha, Sha, Observation,
            [new("services/a", "example/shared", Sha, Sha, true),
             new("products/b", "another/shared", Sha, Sha, true)],
            [new("services/a", "v0.1", Sha, Sha),
             new("products/b", "v0.1", Sha, Sha)]);
        var composition = Success(VersionedComposition.Transform(new(
            Success(ResolvedPublicationTag.Transform(new(Profile.Repository, Tag, [new("v0.1", Sha, null)]))), source)));
        var result = LaboratoryProfilePlan.Transform(new(Profile, composition, Root,
            Success(LaboratoryPort.Transform(new(5100)))));
        Assert.True(result.IsFail);
        Assert.Contains("duplicate IIS name", result.Match(Succ: _ => "", Fail: e => e.ToString()));
    }

    [Fact]
    public void Laboratory_rejects_repository_names_that_cannot_be_IIS_names()
    {
        var source = new VerifiedCompositionObservation(Sha, Sha, Observation,
            [new("services/a", "example/service_one", Sha, Sha, true),
             new("products/b", "example/product.two", Sha, Sha, true)],
            [new("services/a", "v0.1", Sha, Sha),
             new("products/b", "v0.1", Sha, Sha)]);
        var composition = Success(VersionedComposition.Transform(new(
            Success(ResolvedPublicationTag.Transform(new(Profile.Repository, Tag, [new("v0.1", Sha, null)]))), source)));
        var result = LaboratoryProfilePlan.Transform(new(Profile, composition, Root,
            Success(LaboratoryPort.Transform(new(5100)))));
        Assert.True(result.IsFail);
        Assert.Contains("repository name cannot be used", result.Match(Succ: _ => "", Fail: e => e.ToString()));
    }

    [Fact]
    public void Https_layout_preserves_certificate_reference_and_uses_localhost()
    {
        var reference = Success(LocalHttpsCertificateReference.Transform(new(new string('a', 40))));
        Assert.Equal(new string('A', 40), reference.Value);
        Assert.Equal(reference, Success(LocalHttpsCertificateReference.Transform(new(new string('A', 40)))));
        Assert.True(LocalHttpsCertificateReference.Transform(new("not-a-thumbprint")).IsFail);
        var plan = Success(LaboratoryProfilePlan.Transform(new(Profile, Composition, Root,
            Success(LaboratoryPort.Transform(new(5100))), LanguageExt.Prelude.Some(reference))));
        Assert.NotEqual(Plan, plan);
        Assert.Equal("https://localhost:5100/", plan.Targets.First().Binding.Address.Value);
        Assert.Equal("https://localhost:5101/readyz", plan.Targets.Last().HealthAddress.AbsoluteUri);
        Assert.All(plan.Targets, target => Assert.True(LoopbackIisInstallation.IsSupportedBase(new Uri(target.Binding.Address.Value))));
    }

    [Theory]
    [InlineData("https://localhost:5000/", true)]
    [InlineData("https://127.0.0.1:5000/", true)]
    [InlineData("http://127.0.0.1:5000/", true)]
    [InlineData("http://localhost:5000/", false)]
    [InlineData("https://example.invalid:5000/", false)]
    [InlineData("https://localhost:5000/path/", false)]
    [InlineData("https://localhost:5000/?q=x", false)]
    public void Local_coordinated_binding_boundary_is_explicit(string address, bool expected) =>
        Assert.Equal(expected, LoopbackIisInstallation.IsSupportedBase(new Uri(address)));

    [Fact]
    public void Rejects_port_overflow_and_reserved_root()
    {
        Assert.True(LaboratoryPort.Transform(new(80)).Match(Succ: _ => false, Fail: _ => true));
        Assert.True(LaboratoryProfilePlan.Transform(new(Profile, Composition, Root,
            Success(LaboratoryPort.Transform(new(65535))))).Match(Succ: _ => false, Fail: _ => true));
        Assert.True(WindowsInstallDirectory.Transform(new(@"C:\inetpub\NUL")).IsFail);
    }

    [Fact]
    public void Source_resolution_precedes_creation_and_rejects_stale_version()
    {
        int reads = 0, checkouts = 0;
        var algebra = new SourceDiscoveryAlgebra(repository => IO.lift(() =>
        {
            Assert.Equal(Profile.Repository, repository);
            reads++;
            return ImmutableArray.Create(new RemoteTagObservation("v0.1", Sha, null), new RemoteTagObservation("v0.2", Sha, null));
        }), _ => IO.lift(() => { checkouts++; return SourceEvidence; }));
        var effect = PlanLaboratoryProfile.Get(new(Profile, Tag, Root, Success(LaboratoryPort.Transform(new(5100)))));
        Assert.Equal(0, reads);
        Assert.True(effect.Run(new LaboratoryPlanningAlgebra(algebra)).Match(Succ: _ => false, Fail: _ => true));
        Assert.Equal(1, reads);
        Assert.Equal(0, checkouts);
    }

    [Fact]
    public void Wrong_repository_cannot_generate_a_profile()
    {
        var other = Success(Profile.Transform(new(Profile.Name, Success(RepositoryReference.Transform(new("example/other"))), [DeploymentEnvironment.Staging])));
        Assert.True(LaboratoryProfilePlan.Transform(new(other, Composition, Root, Success(LaboratoryPort.Transform(new(5100)))))
            .Match(Succ: _ => false, Fail: _ => true));
    }

    [Fact]
    public void Legacy_local_source_path_and_literal_token_argument_are_rejected()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        const string secret = "synthetic-secret-not-a-real-token";
        Assert.Equal(2, Publisher.Hosting.CommandLine.Run(["lab", "bootstrap", "demo", "example/composition",
            @"C:\source", Root.Value, "5100"], output, error));
        Assert.Equal(2, Publisher.Hosting.CommandLine.Run(["lab", "bootstrap", "demo", "example/composition",
            "v0.1", Root.Value, "5100", secret], output, error));
        Assert.DoesNotContain(secret, output.ToString() + error.ToString());
    }

    [Fact]
    public void Disposable_IIS_provisioning_with_verified_plan()
    {
        if (Environment.GetEnvironmentVariable("APP_PUBLISHER_TEST_IIS") != "true") return;
        Assert.True(OperatingSystem.IsWindows());
        Assert.Equal("true", Environment.GetEnvironmentVariable("GITHUB_ACTIONS"));
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var profile = Success(Profile.Transform(new(Success(ProfileName.Transform(new("ci-lab-" + suffix))), Profile.Repository, [DeploymentEnvironment.Staging])));
        var conflicting = Success(Profile.Transform(new(Success(ProfileName.Transform(new("ci-conflict-" + suffix))), Profile.Repository, [DeploymentEnvironment.Staging])));
        var root = Success(WindowsInstallDirectory.Transform(new(Path.Combine(
            Environment.GetEnvironmentVariable("SystemDrive") + @"\", "inetpub", "applab-" + suffix))));
        var otherRoot = Success(WindowsInstallDirectory.Transform(new(root.Value + "-conflict")));
        var port = Success(LaboratoryPort.Transform(new(42170)));
        var store = Directory.CreateTempSubdirectory("publisher-lab-iis-");
        var source = new LaboratoryPlanningAlgebra(Source());
        var plan = Success(PlanLaboratoryProfile.Get(new(profile, Tag, root, port)).Run(source)).Plan;
        var conflict = Success(PlanLaboratoryProfile.Get(new(conflicting, Tag, otherRoot, port)).Run(source)).Plan;
        var appcmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "inetsrv", "appcmd.exe");
        string RunAppCmd(params string[] args)
        {
            var start = new System.Diagnostics.ProcessStartInfo(appcmd) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var process = System.Diagnostics.Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            Assert.True(process.WaitForExit(30_000));
            Assert.True(process.ExitCode == 0, stderr.GetAwaiter().GetResult());
            return stdout.GetAwaiter().GetResult().Trim();
        }
        var existingSites = RunAppCmd("list", "site", "/text:SITE.NAME");
        var existingPools = RunAppCmd("list", "apppool", "/text:APPPOOL.NAME");
        try
        {
            Assert.False(Directory.Exists(root.Value));
            Assert.Equal(existingSites, RunAppCmd("list", "site", "/text:SITE.NAME"));
            var profiles = new FileProfileRegistry(store.FullName).CreateAlgebra();
            var bindings = new FileBindingRegistry(store.FullName).CreateAlgebra(profiles);
            var runtime = new LaboratoryAlgebra(profiles, bindings, bindings, new LaboratoryIisProvisioner().Provision);
            Success(BootstrapLaboratoryProfile.Get(new(plan)).Run(runtime));
            var observed = new IisEnvironmentInspector().Observe(plan.Bindings).Run();
            var accepted = Success(InitialInstallationCandidate.Transform(new(plan.Composition, plan.Bindings, observed)));
            Assert.Equal(2, accepted.Applications.Count());
            var host = new IisHostPrerequisiteInspector().Observe(accepted).Run();
            Assert.Equal(2, host.Targets.Length);
            Assert.True(host.IsElevated);
            Assert.All(host.Targets, t =>
            {
                Assert.True(t.Is64BitPool);
                Assert.True(t.IntegratedPipeline);
                Assert.True(t.NoManagedClr);
                Assert.True(t.PublisherDirectoryAccess);
            });
            Assert.Equal(2, bindings.List(profile.Name, DeploymentEnvironment.Staging).Run().Length);
            Assert.False(File.Exists(Path.Combine(store.FullName, "profile-" + profile.Name.Value, "production.json")));
            Assert.All(plan.Targets, target =>
            {
                if (RunAppCmd("list", "apppool", target.Pool.Value, "/text:state") == "Started")
                    RunAppCmd("stop", "apppool", "/apppool.name:" + target.Pool.Value);
                LoopbackIisInstallation.RequireSite(target, stopped: true);
                Assert.Equal("Stopped", RunAppCmd("list", "site", target.Binding.Application.SiteName, "/text:state"));
                Assert.Empty(Directory.EnumerateFileSystemEntries(target.Destination.Value));
                Assert.True(WindowsDirectoryAccess.CanMaterialize(target.Destination.Value));
            });
            Assert.True(BootstrapLaboratoryProfile.Get(new(plan)).Run(runtime).Match(Succ: _ => false, Fail: _ => true));
            Assert.True(BootstrapLaboratoryProfile.Get(new(conflict)).Run(runtime).Match(Succ: _ => false, Fail: _ => true));
            Assert.False(Directory.Exists(otherRoot.Value));
        }
        finally
        {
            foreach (var target in plan.Targets)
            {
                string name = target.Binding.Application.SiteName;
                if (RunAppCmd("list", "site", "/text:SITE.NAME").Split(['\r','\n'], StringSplitOptions.RemoveEmptyEntries).Contains(name))
                    RunAppCmd("delete", "site", name);
                if (RunAppCmd("list", "apppool", "/text:APPPOOL.NAME").Split(['\r','\n'], StringSplitOptions.RemoveEmptyEntries).Contains(name))
                    RunAppCmd("delete", "apppool", name);
            }
            if (Directory.Exists(root.Value)) Directory.Delete(root.Value, true);
            store.Delete(true);
        }
        Assert.Equal(existingSites, RunAppCmd("list", "site", "/text:SITE.NAME"));
        Assert.Equal(existingPools, RunAppCmd("list", "apppool", "/text:APPPOOL.NAME"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Bootstrap_checks_conflicts_and_never_registers_after_provision_failure(bool existing, bool failProvision)
    {
        var root = Path.Combine(Path.GetTempPath(), "lab-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var profiles = new FileProfileRegistry(root).CreateAlgebra();
            var bindings = new FileBindingRegistry(root).CreateAlgebra(profiles);
            if (existing) Assert.True(profiles.TryCreate(Profile).Run());
            int calls = 0;
            var composition = Source();
            var runtime = new LaboratoryAlgebra(profiles, bindings, bindings,
                _ => IO.lift(() =>
                {
                    calls++;
                    if (failProvision) throw new InvalidOperationException("synthetic provision failure");
                    return LanguageExt.Prelude.unit;
                }));
            var preview = PlanLaboratoryProfile.Get(new(Profile,
                Tag, Root,
                Success(LaboratoryPort.Transform(new(5100))))).Run(new LaboratoryPlanningAlgebra(composition));
            Assert.Equal(Plan, Success(preview).Plan);
            Assert.Equal(0, calls);
            var effect = BootstrapLaboratoryProfile.Get(new(Plan));
            Assert.Equal(0, calls);
            var result = effect.Run(runtime);
            Assert.Equal(!existing && !failProvision, result.Match(Succ: _ => true, Fail: _ => false));
            Assert.Equal(existing ? 0 : 1, calls);
            var registered = bindings.List(Profile.Name, DeploymentEnvironment.Staging).Run();
            Assert.Equal(!existing && !failProvision ? 2 : 0, registered.Length);
            Assert.Equal(existing || !failProvision, profiles.Find(Profile.Name).Run().IsSome);
            if (!existing && !failProvision)
            {
                Assert.True(effect.Run(runtime).Match(Succ: _ => false, Fail: _ => true));
                Assert.Equal(1, calls);
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
