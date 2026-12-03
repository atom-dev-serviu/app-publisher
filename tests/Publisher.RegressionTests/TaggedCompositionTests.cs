using System.Diagnostics;
using System.Collections.Immutable;
using Publisher.Work.Preparation;
using Publisher.Work.Laboratory;
using Publisher.Work.Laboratory.Features;
using Publisher.Work.Preparation.Features;
using Publisher.Work.Profiles;
using Publisher.Work.Sources;
using Publisher.Work.Publications.Features;
using Publisher.Work.Prerequisites.Features;
using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;

namespace Publisher.RegressionTests;

[Collection("Disposable IIS fixtures")]
public sealed class TaggedCompositionTests
{
    private static T Success<T>(Fin<T> result) => result.Match(Succ: v => v, Fail: e => throw new InvalidOperationException(e.ToString()));

    [Fact]
    public void Tagged_checkout_preserves_pins_and_accepts_an_explicit_nonlatest_participant_tag()
    {
        var fixture = Directory.CreateTempSubdirectory("publisher-pinned-");
        try
        {
            var shared = CreateRepo(fixture.FullName, "shared");
            File.WriteAllText(Path.Combine(shared, "library.txt"), "fixture");
            var sharedCommit = Commit(shared, "shared");

            var service = CreateRepo(fixture.FullName, "service");
            Directory.CreateDirectory(Path.Combine(service, "src"));
            File.WriteAllText(Path.Combine(service, "src", "Service.Hosting.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk.Web\"/>");
            AddLink(service, "dependencies/shared", "example/shared", sharedCommit);
            var serviceCommit = Commit(service, "service");
            Git(service, "tag", "v1.0.0.0-preview.1");
            File.WriteAllText(Path.Combine(service, "new.txt"), "newer version");
            Commit(service, "newer");
            Git(service, "tag", "v1.0.0.0-preview.2");

            var root = CreateRepo(fixture.FullName, "composition");
            Directory.CreateDirectory(Path.Combine(root, "AppHost"));
            File.WriteAllText(Path.Combine(root, "AppHost", "AppHost.csproj"), """
                <Project Sdk="Aspire.AppHost.Sdk/13.6.5"><ItemGroup>
                  <ProjectReference Include="../services/service/src/Service.Hosting.csproj" />
                </ItemGroup></Project>
                """);
            File.WriteAllText(Path.Combine(root, "AppHost", "AppHost.cs"), """
                using Projects;
                var builder = DistributedApplication.CreateBuilder(args);
                builder.AddProject<Service_Hosting>("service-hosting").WithHttpHealthCheck("/healthz");
                builder.Build().Run();
                """);
            AddLink(root, "services/service", "example/service", serviceCommit);
            var manifest = Path.Combine(root, "publication-tags.json");
            File.WriteAllText(manifest, """{"participants":{"services/service":"v1.0.0.0-preview.1"}}""");
            Commit(root, "valid");
            Git(root, "tag", "-a", "v1.0.0.0-preview.1", "-m", "composition");
            var map = new Dictionary<string, string> { ["example/composition"] = root, ["example/service-a"] = serviceA, ["example/service-b"] = serviceB, ["example/shared"] = shared };
            var version = Resolve(root, "v1.0.0.0-preview.1");
            var observation = TaggedCompositionInspector.InspectFixture(version, map);
            var accepted = Success(VersionedComposition.Transform(new(version, observation)));
            Assert.Equal(serviceCommit, Assert.Single(accepted.Participants).Source.Commit.Value);
            Assert.Equal("v1.0.0.0-preview.1", Assert.Single(accepted.Participants).Tag.Value);
            Assert.Equal(2, accepted.Sources.Count());
            Assert.Contains(accepted.Sources, x => x.Path.Value == "services/service/dependencies/shared" && x.Commit.Value == sharedCommit);
            Assert.Single(accepted.Topology.Applications);
            var profile = Success(Profile.Transform(new(Success(ProfileName.Transform(new("fixture"))), version.Repository, [DeploymentEnvironment.Staging])));
            var source = new LaboratoryPlanningAlgebra(new SourceDiscoveryAlgebra(
                _ => IO.lift(() => GitTagReader.ReadLocalRepository(root)),
                resolved => IO.lift(() => TaggedCompositionInspector.InspectFixture(resolved, map))));
            var plan = Success(PlanLaboratoryProfile.Get(new(profile, version.Tag,
                Success(WindowsInstallDirectory.Transform(new(@"C:\inetpub\fixture-lab"))),
                Success(LaboratoryPort.Transform(new(5100))))).Run(source)).Plan;
            Assert.Equal(accepted, plan.Composition);
            Assert.Equal("service-hosting", Assert.Single(plan.Targets).Application.Resource.Value);

            File.WriteAllText(manifest, """{"participants":{"services/service":"v1.0.0.0-preview.2"}}""");
            Commit(root, "mismatch");
            Git(root, "tag", "v1.0.0.0-preview.2");
            var mismatchedVersion = Resolve(root, "v1.0.0.0-preview.2");
            var mismatched = TaggedCompositionInspector.InspectFixture(mismatchedVersion, map);
            Assert.True(VersionedComposition.Transform(new(mismatchedVersion, mismatched)).Match(Succ: _ => false, Fail: _ => true));
            Assert.ThrowsAny<Exception>(() => TaggedCompositionInspector.InspectFixture(version, map));
        }
        finally
        {
            foreach (var file in fixture.EnumerateFiles("*", SearchOption.AllDirectories))
                file.Attributes &= ~FileAttributes.ReadOnly;
            fixture.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Real_dotnet_preparation_requires_every_application_to_publish(bool failSecond, bool unhealthy)
    {
        if (unhealthy && Environment.GetEnvironmentVariable("APP_PUBLISHER_TEST_IIS_EXECUTION") != "true") return;
        var fixture = Directory.CreateTempSubdirectory("publisher-build-");
        PreparationWorkspaceRegistry? registry = null;
        try
        {
            // Two application-owning repositories avoid an ambiguous shared IIS name.
            var serviceA = CreateRepo(fixture.FullName, "service-a");
            var serviceB = CreateRepo(fixture.FullName, "service-b");
            foreach (var name in new[] { "A", "B" })
            {
                var service = name == "A" ? serviceA : serviceB;
                var dir = Directory.CreateDirectory(Path.Combine(service, name)).FullName;
                File.WriteAllText(Path.Combine(dir, name + ".Hosting.csproj"), """
                    <Project Sdk="Microsoft.NET.Sdk.Web">
                      <PropertyGroup>
                        <TargetFramework>net10.0</TargetFramework>
                        <ImplicitUsings>enable</ImplicitUsings>
                      </PropertyGroup>
                    </Project>
                    """);
                File.WriteAllText(Path.Combine(dir, "Program.cs"), failSecond && name == "B"
                    ? "this is not valid C#;"
                    : unhealthy && name == "B" ? """
                      var app = WebApplication.CreateBuilder(args).Build();
                      app.MapGet("/healthz", () => Results.StatusCode(503));
                      app.Run();
                      """
                    : """
                      var app = WebApplication.CreateBuilder(args).Build();
                      app.MapGet("/healthz", (HttpContext context) => app.Configuration["Example:Shared"] == "owner-managed-fixture"
                          && (!app.Configuration.GetValue<bool>("Example:RequireHttps") || context.Request.IsHttps)
                          ? Results.Ok() : Results.StatusCode(503));
                      app.Run();
                      """);
            }
            var serviceACommit = Commit(serviceA, "app a");
            Git(serviceA, "tag", "v0.1");
            var serviceBCommit = Commit(serviceB, "app b");
            Git(serviceB, "tag", "v0.1");

            var root = CreateRepo(fixture.FullName, "composition");
            Directory.CreateDirectory(Path.Combine(root, "AppHost"));
            File.WriteAllText(Path.Combine(root, "AppHost", "AppHost.csproj"), """
                <Project Sdk="Aspire.AppHost.Sdk/13.6.5"><ItemGroup>
                  <ProjectReference Include="../services/service-a/A/A.Hosting.csproj" />
                  <ProjectReference Include="../services/service-b/B/B.Hosting.csproj" />
                </ItemGroup></Project>
                """);
            File.WriteAllText(Path.Combine(root, "AppHost", "AppHost.cs"), """
                using Projects;
                var builder = DistributedApplication.CreateBuilder(args);
                var a = builder.AddProject<A_Hosting>("app-a").WithHttpHealthCheck("/healthz");
                builder.AddProject<B_Hosting>("app-b").WaitFor(a).WithHttpHealthCheck("/healthz");
                builder.Build().Run();
                """);
            File.WriteAllText(Path.Combine(root, "NuGet.Config"), """
                <configuration><packageSources><clear/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources></configuration>
                """);
            AddLink(root, "services/service-a", "example/service-a", serviceACommit);
            AddLink(root, "services/service-b", "example/service-b", serviceBCommit);
            File.WriteAllText(Path.Combine(root, "publication-tags.json"),
                """{"participants":{"services/service-a":"v0.1","services/service-b":"v0.1"}}""");
            File.WriteAllText(Path.Combine(root, "publication-configuration.json"), """
                {
                  "format":2,
                  "applications":[
                    {"resource":"app-a","settings":{"Example":{"Shared":null,"Enabled":null,"RequireHttps":null}}},
                    {"resource":"app-b","settings":{"Example":{"Shared":null,"Enabled":null,"RequireHttps":null,"ServiceUrl":null}}}
                  ]
                }
                """);
            Commit(root, "composition");
            Git(root, "tag", "v0.1");

            registry = PreparationWorkspaceRegistry.ForFixture(new Dictionary<string, string>
            {
                ["example/composition"] = root, ["example/service-a"] = serviceA, ["example/service-b"] = serviceB
            });
            var builder = new DotnetArtifactBuilder(registry, generateEnvironmentTemplate: true);
            var nameValue = Success(ProfileName.Transform(new("example")));
            var repo = Success(RepositoryReference.Transform(new("example/composition")));
            var profile = Success(Profile.Transform(new(nameValue, repo, [DeploymentEnvironment.Staging])));
            var profiles = new ProfileAlgebra(_ => IO.lift(() => false),
                _ => IO.lift(() => LanguageExt.Prelude.Some(profile)),
                () => IO.lift(() => ImmutableArray.Create(profile)));
            var sources = new SourceAlgebra(profiles, _ => IO.lift(() => GitTagReader.ReadLocalRepository(root)));
            string? workspace = null;
            var runtime = new PreparationAlgebra(sources,
                v => registry.Acquire(v).Map(obs => { workspace = obs.Directory; return obs; }),
                builder.Restore, builder.Build, builder.Publish);
            // Generate the templates from the verified source without calling a
            // build effect. This also verifies that the source checkout is removed.
            if (!failSecond && !unhealthy)
            {
                var profileRoot = Path.Combine(fixture.FullName, "profiles");
                Assert.True(new FileProfileRegistry(profileRoot).CreateAlgebra().TryCreate(profile).Run());
                string? acquired = null;
                var templates = new Publisher.Work.Prerequisites.ConfigurationTemplateAlgebra(sources,
                    v => IO.lift(() =>
                    {
                        var checkout = TaggedCompositionInspector.AcquireFixture(v, new Dictionary<string, string>
                        {
                            ["example/composition"] = root, ["example/service-a"] = serviceA, ["example/service-b"] = serviceB
                        });
                        acquired = checkout.Workspace.FullName;
                        return TaggedCompositionInspector.ReadConfiguration(checkout);
                    }), new FileConfigurationTemplates(profileRoot).Create);
                var tag = Success(PublicationTag.Transform(new("v0.1")));
                Assert.True(GenerateConfigurationTemplates.Get(new(nameValue, tag, DeploymentEnvironment.Production))
                    .Run(templates).IsFail);
                Assert.Null(acquired);
                var effect = GenerateConfigurationTemplates.Get(new(nameValue, tag, DeploymentEnvironment.Staging));
                Assert.Null(acquired);
                var generated = Success(effect.Run(templates));
                Assert.NotNull(acquired);
                Assert.False(Directory.Exists(acquired));
                Assert.Equal(2, generated.Contract.Applications.Count());
                Assert.Contains("\"Shared\": null", File.ReadAllText(Path.Combine(generated.Directory,
                    "app-app-a", "appsettings.Staging.json")));
                Assert.Contains("\"ServiceUrl\": null", File.ReadAllText(Path.Combine(generated.Directory,
                    "app-app-b", "appsettings.Staging.json")));
                Assert.True(effect.Run(templates).IsFail);
                Assert.False(Directory.Exists(acquired));
            }
            var outcome = PrepareComposition.Get(new(nameValue, Success(PublicationTag.Transform(new("v0.1"))),
                DeploymentEnvironment.Staging)).Run(runtime);
            Assert.NotNull(workspace);
            var aDirectory = Path.Combine(workspace!, "artifacts", "app-a");
            var bDirectory = Path.Combine(workspace!, "artifacts", "app-b");
            if (failSecond)
            {
                var error = outcome.Match(Succ: _ => throw new InvalidOperationException("Invalid build accepted."), Fail: e => e.ToString());
                Assert.Contains("build failed for app-b", error);
                Assert.True(File.Exists(Path.Combine(aDirectory, "A.Hosting.dll")));
                Assert.False(Directory.Exists(bDirectory));
            }
            else
            {
                var prepared = Success(outcome).Preparation;
                Assert.Equal(2, prepared.Applications.Count());
                foreach (var application in prepared.Applications)
                {
                    var requirements = DotnetArtifactRuntimeInspector.ReadApplication(application);
                    Assert.Equal("net10.0", requirements.TargetFramework);
                    Assert.Equal(2, requirements.Frameworks.Length);
                }
                if (OperatingSystem.IsWindows())
                {
                    var evidence = new DotnetArtifactRuntimeInspector().Observe(prepared).Run();
                    Assert.Equal(4, Success(ArtifactRuntimeCompatibility.Transform(new(prepared, evidence))).Selections.Count());
                }
                var declaration = registry.ReadOperationalConfiguration(prepared.Workspace).Run();
                Assert.Equal(2, declaration.Applications.Length);
                // An altered working-tree declaration cannot replace the captured Git blob.
                File.WriteAllText(Path.Combine(prepared.Workspace.Directory.Value, "source", "publication-configuration.json"), "{}");
                Assert.Equal(2, registry.ReadOperationalConfiguration(prepared.Workspace).Run().Applications.Length);
                Assert.True(File.Exists(Path.Combine(aDirectory, "A.Hosting.dll")));
                Assert.True(File.Exists(Path.Combine(bDirectory, "B.Hosting.dll")));
                foreach (var artifact in new[] { aDirectory, bDirectory })
                {
                    var config = File.ReadAllText(Path.Combine(artifact, "web.config"));
                    Assert.Contains("ASPNETCORE_ENVIRONMENT", config);
                    Assert.Contains("Staging", config);
                    Assert.Contains("\"Enabled\": null", File.ReadAllText(Path.Combine(artifact, "appsettings.Staging.json")));
                    Assert.False(File.Exists(Path.Combine(artifact, "appsettings.Production.json")));
                }
                if (OperatingSystem.IsWindows() && !unhealthy &&
                    Environment.GetEnvironmentVariable("APP_PUBLISHER_TEST_IIS") != "true")
                    ExerciseManualFilePublication(fixture.FullName, registry, builder, prepared);
                if (Environment.GetEnvironmentVariable("APP_PUBLISHER_TEST_IIS_EXECUTION") == "true")
                    ExerciseIisInstallation(fixture.FullName, registry, builder, prepared, unhealthy,
                        () => Success(PrepareComposition.Get(new(nameValue, Success(PublicationTag.Transform(new("v0.1"))),
                            DeploymentEnvironment.Staging)).Run(runtime)).Preparation);
            }
            registry.DeleteOwnedWorkspaces();
            Assert.False(Directory.Exists(workspace));
            registry = null;
        }
        finally
        {
            registry?.DeleteOwnedWorkspaces();
            foreach (var file in fixture.EnumerateFiles("*", SearchOption.AllDirectories))
                file.Attributes &= ~FileAttributes.ReadOnly;
            fixture.Delete(recursive: true);
        }
    }

    private static void ExerciseManualFilePublication(string fixture, PreparationWorkspaceRegistry registry,
        DotnetArtifactBuilder builder, PreparedComposition prepared)
    {
        // Deliberately do not provision or query IIS; the profile's site/pool
        // names are proposed future identities only.
        var profile = Success(Profile.Transform(new(Success(ProfileName.Transform(new("manual-fixture"))),
            prepared.Workspace.Composition.Version.Repository, [DeploymentEnvironment.Staging])));
        var root = Success(WindowsInstallDirectory.Transform(new(Path.Combine(fixture, "manual-targets"))));
        var layout = Success(LaboratoryProfilePlan.Transform(new(profile, prepared.Workspace.Composition, root,
            Success(LaboratoryPort.Transform(new(42880))))));
        foreach (var target in layout.Targets) Directory.CreateDirectory(target.Destination.Value);
        var observed = new PhysicalDestinationInspector().Observe(layout.Bindings).Run();
        Assert.Empty(observed.Targets);
        Assert.Empty(observed.VirtualDirectories);
        var plan = Success(InitialInstallationCandidate.Transform(new(layout.Composition, layout.Bindings, observed, true)));
        var stage = Success(StagedInitialInstallation.Transform(new(plan, prepared, observed, builder.ObserveArtifacts(prepared).Run())));
        var journalRoot = Path.Combine(fixture, "manual-journal");
        var journal = new FilePublicationJournal(journalRoot).CreateAlgebra();
        var runtime = new ManualFileInstallation(registry, Path.Combine(fixture, "profiles"), journalRoot).CreateAlgebra(journal);
        var published = Success(ExecuteInitialInstallation.Get(new(stage)).Run(runtime)).Attempt;
        Assert.True(published.FilesPublished);
        Assert.False(published.Succeeded);
        Assert.DoesNotContain(published.CurrentState.Events, e =>
            e.Kind == PublicationEventKind.StartRequested || e.Kind == PublicationEventKind.HealthVerified);
        Assert.Equal(published, Success(GetPublicationAttempt.Get(new(published.CurrentState.Id)).Run(journal)).Attempt);
        Assert.False(Directory.Exists(prepared.Workspace.Directory.Value));
        foreach (var target in plan.Applications)
        {
            var file = Path.Combine(target.Destination.Value, "appsettings.Staging.json");
            Assert.Contains("\"Shared\": null", File.ReadAllText(file));
            Assert.True(File.Exists(Path.Combine(target.Destination.Value, "web.config")));
            File.WriteAllText(file, """{"Example":{"Shared":"owner-managed-fixture"}}""");
        }
        var occupied = new PhysicalDestinationInspector().Observe(layout.Bindings).Run();
        Assert.True(InitialInstallationCandidate.Transform(new(layout.Composition, layout.Bindings, occupied, true)).IsFail);
        Assert.All(plan.Applications, app => Assert.Contains("owner-managed-fixture",
            File.ReadAllText(Path.Combine(app.Destination.Value, "appsettings.Staging.json"))));
    }

    private static void ExerciseIisInstallation(string fixture, PreparationWorkspaceRegistry registry,
        DotnetArtifactBuilder builder, PreparedComposition prepared, bool unhealthy, Func<PreparedComposition> prepareFresh)
    {
        Assert.True(OperatingSystem.IsWindows());
        Assert.Equal("true", Environment.GetEnvironmentVariable("GITHUB_ACTIONS"));
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var profile = Success(Profile.Transform(new(Success(ProfileName.Transform(new("ci-exec-" + suffix))),
            prepared.Workspace.Composition.Version.Repository, [DeploymentEnvironment.Staging])));
        var root = Success(WindowsInstallDirectory.Transform(new(Path.Combine(
            Environment.GetEnvironmentVariable("SystemDrive") + @"\", "inetpub", "app-exec-" + suffix))));
        Option<LocalHttpsCertificateReference> certificate = Option<LocalHttpsCertificateReference>.None;
        if (!unhealthy)
        {
            var thumbprint = Environment.GetEnvironmentVariable("APP_PUBLISHER_TEST_TLS_THUMBPRINT");
            Assert.False(string.IsNullOrWhiteSpace(thumbprint));
            var reference = Success(LocalHttpsCertificateReference.Transform(new(thumbprint!)));
            LocalHttpsCertificateInspector.RequireTrusted(reference, "localhost");
            Assert.Throws<InvalidOperationException>(() => LocalHttpsCertificateInspector.RequireTrusted(reference, "127.0.0.1"));
            certificate = LanguageExt.Prelude.Some(reference);
        }
        var lab = Success(LaboratoryProfilePlan.Transform(new(profile, prepared.Workspace.Composition, root,
            Success(LaboratoryPort.Transform(new(42280))), certificate)));
        Assert.All(lab.Targets, target => Assert.Equal(unhealthy ? "http" : "https", new Uri(target.Binding.Address.Value).Scheme));
        var appcmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "inetsrv", "appcmd.exe");
        string Query(params string[] args) => IisEnvironmentInspector.Run(appcmd, args).Trim();
        var existingSites = Query("list", "site", "/text:SITE.NAME");
        var existingPools = Query("list", "apppool", "/text:APPPOOL.NAME");
        try
        {
            new LaboratoryIisProvisioner().Provision(lab).Run();
            // No published files yet; fixture resources only.
            foreach (var target in lab.Targets)
            {
                if (Query("list", "apppool", target.Pool.Value, "/text:state") == "Started")
                    Query("stop", "apppool", "/apppool.name:" + target.Pool.Value);
            }
            var observed = new IisEnvironmentInspector().Observe(lab.Bindings).Run();
            var plan = Success(InitialInstallationCandidate.Transform(new(lab.Composition, lab.Bindings, observed)));
            var stage = Success(StagedInitialInstallation.Transform(new(plan, prepared, observed, builder.ObserveArtifacts(prepared).Run())));
            var journal = new FilePublicationJournal(Path.Combine(fixture, "journal")).CreateAlgebra();
            PublicationAttemptId? cancelledId = null;
            var cancelJournal = new Publisher.Work.Publications.PublicationJournalAlgebra(journal.NewId, journal.Now,
                attempt => journal.TryCreate(attempt).Map(written =>
                {
                    if (written) cancelledId = attempt.CurrentState.Id;
                    return written;
                }), journal.Find, journal.TryAdvance);
            // First, prove recovery on actual file copies with a cancellation
            // before the first startup. The failed workspace remains diagnostic evidence.
            using var cancel = new CancellationTokenSource();
            var fixtureProfileRoot = Path.Combine(fixture, "profiles");
            var fixtureJournalRoot = Path.Combine(fixture, "journal");
            var baseRuntime = new LoopbackIisInstallation(registry, fixtureProfileRoot, fixtureJournalRoot,
                _ => IO.lift<Unit>(() => throw new InvalidOperationException("Cancelled fixture must never begin configuration handoff.")), cancel.Token)
                .CreateAlgebra(cancelJournal);
            var cancelling = new Publisher.Work.Publications.InstallationExecutionAlgebra(cancelJournal,
                baseRuntime.Revalidate, (target, artifact) => baseRuntime.Copy(target, artifact).Map(u =>
                {
                    if (target.Application.Resource == plan.Applications.Last().Application.Resource) cancel.Cancel();
                    return u;
                }), baseRuntime.Start, baseRuntime.VerifyHealth, baseRuntime.RecoverBeforeStartup,
                baseRuntime.CleanupWorkspace, baseRuntime.CancellationRequested);
            var cancelled = ExecuteInitialInstallation.Get(new(stage)).Run(cancelling);
            Assert.True(cancelled.IsFail, cancelled.Match(Succ: _ => "", Fail: e => e.ToString()));
            Assert.True(cancelledId is not null, cancelled.Match(Succ: _ => "", Fail: e => e.ToString()));
            var recovered = Success(GetPublicationAttempt.Get(new(cancelledId!)).Run(journal)).Attempt;
            Assert.True(recovered.RecoveryVerified, cancelled.Match(Succ: _ => "", Fail: e => e.ToString()));
            Assert.False(recovered.StartupMayHaveOccurred);
            Assert.Equal(2, recovered.CurrentState.Events.Count(e => e.Kind == PublicationEventKind.CopyVerified));
            Assert.All(lab.Targets, target =>
            {
                Assert.Empty(Directory.EnumerateFileSystemEntries(target.Destination.Value));
                Assert.Equal("Stopped", Query("list", "site", target.Binding.Application.SiteName, "/text:state"));
            });

            // A new publication gets a newly acquired and built workspace.
            var priorWorkspace = prepared.Workspace;
            prepared = prepareFresh();
            Assert.NotEqual(priorWorkspace.Id, prepared.Workspace.Id);
            Assert.NotEqual(priorWorkspace.Directory, prepared.Workspace.Directory);
            observed = new IisEnvironmentInspector().Observe(lab.Bindings).Run();
            plan = Success(InitialInstallationCandidate.Transform(new(lab.Composition, lab.Bindings, observed)));
            stage = Success(StagedInitialInstallation.Transform(new(plan, prepared, observed, builder.ObserveArtifacts(prepared).Run())));
            PublicationAttemptId? attemptId = null;
            var trackedJournal = new Publisher.Work.Publications.PublicationJournalAlgebra(journal.NewId, journal.Now,
                attempt => journal.TryCreate(attempt).Map(written =>
                {
                    if (written) attemptId = attempt.CurrentState.Id;
                    return written;
                }), journal.Find, journal.TryAdvance);
            var grounded = new LoopbackIisInstallation(registry, fixtureProfileRoot, fixtureJournalRoot, staged => IO.lift(() =>
                {
                    Assert.NotNull(attemptId);
                    var handoff = Success(GetPublicationAttempt.Get(new(attemptId!)).Run(journal)).Attempt;
                    Assert.True(handoff.OwnerConfigurationMayHaveChanged);
                    Assert.False(handoff.StartupMayHaveOccurred);
                    Assert.False(handoff.ConfigurationConfirmed);
                    foreach (var target in staged.Plan.Applications)
                    {
                        Assert.Equal("Stopped", Query("list", "site", target.Binding.Application.SiteName, "/text:state"));
                        var settings = Path.Combine(target.Destination.Value, "appsettings.Staging.json");
                        Assert.Contains("\"Shared\": null", File.ReadAllText(settings));
                        File.WriteAllText(settings, unhealthy
                            ? """{"Example":{"Shared":"owner-managed-fixture","RequireHttps":false}}"""
                            : """{"Example":{"Shared":"owner-managed-fixture","RequireHttps":true}}""");
                    }
                    return LanguageExt.Prelude.unit;
                }), healthTimeout: unhealthy ? TimeSpan.FromSeconds(30) : null)
                .CreateAlgebra(trackedJournal);
            var runtime = grounded;
            var result = ExecuteInitialInstallation.Get(new(stage)).Run(runtime);
            if (unhealthy)
            {
                Assert.True(result.IsFail);
                Assert.NotNull(attemptId);
                var recorded = Success(GetPublicationAttempt.Get(new(attemptId!)).Run(journal)).Attempt;
                Assert.True(recorded.InterventionRequired);
                Assert.True(recorded.StartupMayHaveOccurred);
                Assert.False(recorded.RecoveryVerified);
                Assert.False(recorded.Succeeded);
                Assert.True(Directory.Exists(prepared.Workspace.Directory.Value));
                Assert.All(lab.Targets, target =>
                {
                    Assert.Equal("Started", Query("list", "site", target.Binding.Application.SiteName, "/text:state"));
                    Assert.True(File.Exists(Path.Combine(target.Destination.Value, "web.config")));
                });
                return;
            }
            var installed = Success(result).Attempt;
            Assert.True(installed.Succeeded);
            Assert.True(installed.ConfigurationConfirmed);
            Assert.DoesNotContain("owner-managed-fixture", File.ReadAllText(Path.Combine(fixtureJournalRoot,
                "attempt-" + installed.CurrentState.Id.Value.ToString("N") + ".json")));
            Assert.All(lab.Targets, target => Assert.Contains("owner-managed-fixture",
                File.ReadAllText(Path.Combine(target.Destination.Value, "appsettings.Staging.json"))));
            Assert.Equal(installed, Success(GetPublicationAttempt.Get(new(installed.CurrentState.Id)).Run(journal)).Attempt);
            Assert.False(Directory.Exists(prepared.Workspace.Directory.Value));
            Assert.True(Directory.Exists(priorWorkspace.Directory.Value));
            Assert.All(lab.Targets, target =>
            {
                Assert.Equal("Started", Query("list", "site", target.Binding.Application.SiteName, "/text:state"));
                Assert.True(File.Exists(Path.Combine(target.Destination.Value, "web.config")));
            });
        }
        finally
        {
            // Disposable test teardown only; not a production recovery mechanism.
            foreach (var target in lab.Targets)
            {
                var name = target.Binding.Application.SiteName;
                if (IisEnvironmentInspector.Lines(Query("list", "site", "/text:SITE.NAME")).Contains(name))
                {
                    if (Query("list", "site", name, "/text:state") == "Started") Query("stop", "site", "/site.name:" + name);
                    Query("delete", "site", name);
                }
                if (IisEnvironmentInspector.Lines(Query("list", "apppool", "/text:APPPOOL.NAME")).Contains(name))
                {
                    if (Query("list", "apppool", name, "/text:state") == "Started") Query("stop", "apppool", "/apppool.name:" + name);
                    Query("delete", "apppool", name);
                }
            }
            // IIS worker shutdown can lag the stop command on a disposable runner.
            for (int attempt = 0; Directory.Exists(root.Value) && attempt < 20; attempt++)
            {
                try { Directory.Delete(root.Value, true); }
                catch (IOException) when (attempt < 19) { Thread.Sleep(500); }
            }
            Assert.Equal(existingSites, Query("list", "site", "/text:SITE.NAME"));
            Assert.Equal(existingPools, Query("list", "apppool", "/text:APPPOOL.NAME"));
        }
    }

    private static ResolvedPublicationTag Resolve(string root, string tag) =>
        Success(ResolvedPublicationTag.Transform(new(Success(RepositoryReference.Transform(new("example/composition"))),
            Success(PublicationTag.Transform(new(tag))), GitTagReader.ReadLocalRepository(root))));

    private static string CreateRepo(string parent, string name)
    {
        var path = Directory.CreateDirectory(Path.Combine(parent, name)).FullName;
        Git(path, "init", "--quiet");
        Git(path, "config", "user.name", "Fixture");
        Git(path, "config", "user.email", "fixture@example.invalid");
        return path;
    }

    private static void AddLink(string root, string path, string repository, string commit)
    {
        File.AppendAllText(Path.Combine(root, ".gitmodules"),
            $"[submodule \"{path}\"]\n path = {path}\n url = https://github.com/{repository}.git\n");
        Git(root, "update-index", "--add", "--cacheinfo", "160000," + commit + "," + path);
    }

    private static string Commit(string root, string message)
    {
        // Stage regular files without a working-tree submodule directory so the
        // explicit gitlink in the index is not removed by git add -A.
        foreach (var file in Directory.EnumerateFiles(root))
            Git(root, "add", "--", Path.GetFileName(file));
        foreach (var directory in Directory.EnumerateDirectories(root).Where(p => Path.GetFileName(p) != ".git"))
            Git(root, "add", "--", Path.GetFileName(directory));
        Git(root, "commit", "--quiet", "-m", message);
        return Git(root, "rev-parse", "HEAD").Trim();
    }

    private static string Git(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = directory, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in arguments) start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(30_000));
        Assert.True(process.ExitCode == 0, stderr.GetAwaiter().GetResult());
        return stdout.GetAwaiter().GetResult();
    }
}
