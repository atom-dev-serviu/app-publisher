using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Grounding;
using Publisher.Work.Publications.Features;
using Publisher.Work.Publications;
using Publisher.Work.Prerequisites;
using Publisher.Work.Prerequisites.Features;
using VSlices.Spaces;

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

    private static IisEnvironmentObservation Manual(bool sdk = true, bool empty = true, bool linked = false, long free = 1000) =>
        new(sdk, [], [], [new("service-a", @"C:\Apps\A", true, empty, linked, free),
            new("product-b", @"C:\Apps\B", true, true, false, free)]);

    [Fact]
    public void Explicit_iis_absolution_accepts_only_real_authorized_physical_evidence()
    {
        var c = Composition();
        var set = Success(DeploymentBindingSet.Transform(new(Profile, DeploymentEnvironment.Staging, c.Topology, Bindings())));
        var plan = Success(InitialInstallationCandidate.Transform(new(c, set, Manual(), true)));
        Assert.True(plan.IisStatusAbsolved);
        Assert.Equal(2, plan.Applications.Count());
        Assert.True(InitialInstallationCandidate.Transform(new(c, set, Manual())).IsFail);
        Assert.True(InitialInstallationCandidate.Transform(new(c, set, Observe(), true)).IsFail);
        foreach (var bad in new[] { Manual(sdk: false), Manual(empty: false), Manual(linked: true), Manual(free: 0),
            Manual() with { ManualDestinations = Manual().ManualDestinations.RemoveAt(0) },
            Manual() with { ManualDestinations = Manual().ManualDestinations.SetItem(0,
                Manual().ManualDestinations[0] with { PhysicalPath = @"D:\Other" }) } })
            Assert.True(InitialInstallationCandidate.Transform(new(c, set, bad, true)).IsFail);
        var facts = new HostPrerequisiteObservation(false, true, true, false,
            [new("service-a", false, false, false, true), new("product-b", false, false, false, true)], true);
        Assert.True(HostPrerequisites.Transform(new(plan, facts)).IsSucc);
        Assert.True(HostPrerequisites.Transform(new(plan, facts with { NetCoreRuntime10 = false })).IsFail);
        Assert.True(HostPrerequisites.Transform(new(plan, facts with { IisStatusAbsolved = false })).IsFail);
        Assert.True(HostPrerequisites.Transform(new(plan, facts with { Targets = facts.Targets.SetItem(0,
            facts.Targets[0] with { PublisherDirectoryAccess = false }) })).IsFail);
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

    private static StagedInitialInstallation JournalStage(bool manual = false)
    {
        var c = Composition();
        var bindings = Success(DeploymentBindingSet.Transform(new(Profile, DeploymentEnvironment.Staging, c.Topology, Bindings())));
        var facts = manual ? Manual() : Observe();
        var plan = Success(InitialInstallationCandidate.Transform(new(c, bindings, facts, manual)));
        var workspace = Success(PreparationWorkspace.Transform(new(Version(), new SourceWorkspaceObservation(
            Guid.NewGuid(), Path.GetFullPath(Path.Combine(Path.GetTempPath(), "journal-fixture-" + Guid.NewGuid().ToString("N"))), CompositionEvidence()))));
        var hash = new string('a', 64);
        var artifacts = c.Topology.Applications.Select(a => new ArtifactObservation(a.Resource.Value,
            Path.Combine(workspace.Directory.Value, "artifacts", a.Resource.Value), "Staging",
            [new("web.config", hash, 10), new("Hosting.dll", hash, 10), new("Hosting.deps.json", hash, 10),
                new("Hosting.runtimeconfig.json", hash, 10), new("appsettings.Staging.json", hash, 10)])).ToImmutableArray();
        var prepared = Success(PreparedComposition.Transform(new(workspace, DeploymentEnvironment.Staging,
            workspace.Composition.Topology.Applications.Select(a => Success(PreparedApplication.Transform(new(workspace,
                a, DeploymentEnvironment.Staging, artifacts.Single(f => f.Resource == a.Resource.Value))))).ToImmutableArray())));
        return Success(StagedInitialInstallation.Transform(new(plan, prepared, facts, artifacts)));
    }

    [Fact]
    public void Runtime_compatibility_covers_every_artifact_and_requires_compatible_patch()
    {
        var stage = JournalStage();
        var preparation = stage.Preparation;
        var apps = preparation.Applications.Select(a => new ApplicationRuntimeObservation(a.Application.Resource.Value,
            "Hosting.dll", "net10.0", false, [new("Microsoft.NETCore.App", "10.0.3"), new("Microsoft.AspNetCore.App", "10.0.3")])).ToImmutableArray();
        var observation = new ArtifactRuntimeObservation(preparation.Workspace.Id.Value, true, apps,
            [new("Microsoft.NETCore.App", "10.0.4"), new("Microsoft.AspNetCore.App", "10.0.5"),
                new("Microsoft.NETCore.App", "10.0.2"), new("Microsoft.AspNetCore.App", "10.0.99-preview.1")]);
        var accepted = Success(ArtifactRuntimeCompatibility.Transform(new(preparation, observation)));
        Assert.Equal(4, accepted.Selections.Count());
        Assert.All(accepted.Selections, f => Assert.True(f.Available >= f.Required));
        Assert.Equal(accepted, Success(ArtifactRuntimeCompatibility.Transform(new(preparation,
            observation with { Installed = observation.Installed.Reverse().ToImmutableArray(), Applications = apps.Reverse().ToImmutableArray() }))));
        foreach (var bad in new[] {
            observation with { X64Host = false },
            observation with { WorkspaceId = Guid.NewGuid() },
            observation with { Applications = apps.RemoveAt(0) },
            observation with { Applications = apps.SetItem(0, apps[0] with { EntryAssembly = "Unrelated.dll" }) },
            observation with { Applications = apps.SetItem(0, apps[0] with { ExactVersionOnly = true }) },
            observation with { Applications = apps.SetItem(0, apps[0] with { TargetFramework = "net9.0" }) },
            observation with { Installed = [new("Microsoft.NETCore.App", "10.0.2"), new("Microsoft.AspNetCore.App", "10.0.2")] },
            observation with { Installed = [new("Microsoft.NETCore.App", "11.0.0"), new("Microsoft.AspNetCore.App", "11.0.0")] },
            observation with { Installed = [new("Microsoft.NETCore.App", "10.0.4")] }
        }) Assert.True(ArtifactRuntimeCompatibility.Transform(new(preparation, bad)).IsFail);
        var host = new HostPrerequisiteObservation(true, true, true, true,
            [new("service-a", true, true, true, true), new("product-b", true, true, true, true)]);
        int calls = 0;
        var runtime = new StagedPrerequisiteAlgebra(_ => IO.lift(() => host), _ => IO.lift(() => { calls++; return observation; }));
        var check = CheckStagedPrerequisites.Get(new(stage));
        Assert.Equal(0, calls);
        Success(check.Run(runtime));
        Assert.Equal(1, calls);
        Assert.True(check.Run(new StagedPrerequisiteAlgebra(_ => IO.lift(() => host with { AspNetCoreModuleRegistered = false }),
            _ => IO.lift(() => { calls++; return observation; }))).IsFail);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Configuration_declaration_accepts_only_null_shapes_and_complete_application_coverage()
    {
        var stage = JournalStage();
        const string json = """
            {"format":2,"applications":[
              {"resource":"service-a","settings":{"ConnectionStrings":{"Database":null},"ApplyMigrationsOnStartup":null}},
              {"resource":"product-b","settings":{"Example":{"AllowedCallers":[null,{"Name":null}],"Secret":null}}}
            ]}
            """;
        var declaration = OperationalConfigurationFile.Parse(json);
        var contract = Success(OperationalConfigurationContract.Transform(new(stage.Plan.Composition, declaration)));
        var reordered = Success(OperationalConfigurationContract.Transform(new(stage.Plan.Composition,
            declaration with { Applications = declaration.Applications.Reverse().ToImmutableArray() })));
        Assert.Equal(contract, reordered);
        Assert.Equal(contract.GetHashCode(), reordered.GetHashCode());
        Assert.Contains("\"Database\": null", contract.Applications.Single(a => a.Resource.Value == "service-a").Json);
        Assert.Contains("\"AllowedCallers\"", contract.Applications.Single(a => a.Resource.Value == "product-b").Json);
        foreach (var bad in new[] { declaration with { Format = 1 },
            declaration with { Applications = declaration.Applications.RemoveAt(0) },
            declaration with { Applications = declaration.Applications.Add(declaration.Applications[0]) } })
            Assert.True(OperationalConfigurationContract.Transform(new(stage.Plan.Composition, bad)).IsFail);
        foreach (var shape in new[] { """{"Password":"synthetic-secret"}""", """{"Enabled":true}""",
            """{"Number":1}""", """{"A":null,"a":null}""", """{"A:B":null}""", """{"A":[null,1]}""", "null" })
        {
            using var parsed = System.Text.Json.JsonDocument.Parse(shape);
            var bad = declaration with { Applications = declaration.Applications.SetItem(0,
                declaration.Applications[0] with { Settings = parsed.RootElement.Clone() }) };
            var result = OperationalConfigurationContract.Transform(new(stage.Plan.Composition, bad));
            Assert.True(result.IsFail);
            Assert.DoesNotContain("synthetic-secret", result.Match(Succ: _ => "", Fail: e => e.ToString()));
        }
    }

    [Fact]
    public void Configuration_templates_are_profile_environment_version_scoped_and_never_overwritten()
    {
        var stage = JournalStage();
        var profile = Success(Publisher.Spaces.Definitions.Profile.Transform(new(Profile,
            stage.Plan.Composition.Version.Repository, [DeploymentEnvironment.Staging])));
        var declaration = OperationalConfigurationFile.Parse("""
            {"format":2,"applications":[{"resource":"service-a","settings":{"ConnectionStrings":{"Database":null}}},
              {"resource":"product-b","settings":{"Example":{"Secret":null}}}]}
            """);
        var contract = Success(OperationalConfigurationContract.Transform(new(stage.Plan.Composition, declaration)));
        var root = Directory.CreateTempSubdirectory("publisher-config-template-");
        try
        {
            var profiles = new FileProfileRegistry(root.FullName).CreateAlgebra();
            Assert.True(profiles.TryCreate(profile).Run());
            var writer = new FileConfigurationTemplates(root.FullName);
            Assert.ThrowsAny<Exception>(() => writer.Create(profile, DeploymentEnvironment.Production, contract).Run());
            var path = writer.Create(profile, DeploymentEnvironment.Staging, contract).Run();
            Assert.EndsWith(Path.Combine("Staging", stage.Plan.Composition.Version.Tag.Value), path);
            var file = Path.Combine(path, "app-service-a", "appsettings.Staging.json");
            Assert.Contains("\"Database\": null", File.ReadAllText(file));
            File.WriteAllText(file, """{"ConnectionStrings":{"Database":"synthetic-owner-value"}}""");
            Assert.ThrowsAny<Exception>(() => writer.Create(profile, DeploymentEnvironment.Staging, contract).Run());
            Assert.Contains("synthetic-owner-value", File.ReadAllText(file));
            Assert.False(Directory.Exists(Path.Combine(root.FullName, "profile-" + profile.Name.Value, "configuration-templates", "Production")));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void Publication_journal_persists_complete_evidence_and_refuses_false_success_or_recovery_after_start_intent()
    {
        var directory = Directory.CreateTempSubdirectory("publisher-journal-");
        try
        {
            var runtime = new FilePublicationJournal(Path.Combine(directory.FullName, "journal")).CreateAlgebra();
            var opened = Success(OpenPublicationAttempt.Get(new(JournalStage())).Run(runtime)).Attempt;
            var id = opened.CurrentState.Id;
            var restarted = new FilePublicationJournal(Path.Combine(directory.FullName, "journal")).CreateAlgebra();
            PublicationAttempt Read() => Success(GetPublicationAttempt.Get(new(id)).Run(restarted)).Attempt;
            Assert.Equal(opened, Read());
            Assert.True(OpenPublicationAttempt.Get(new(JournalStage())).Run(runtime).Match(Succ: _ => false, Fail: _ => true));
            Assert.Equal(opened.GetHashCode(), Read().GetHashCode());
            Fin<RecordPublicationEvent.Response> Event(PublicationEventKind kind, string? resource = null) =>
                RecordPublicationEvent.Get(new(id, kind, resource is null ? Option<ApplicationResourceReference>.None :
                    LanguageExt.Prelude.Some(Success(ApplicationResourceReference.Transform(new(resource)))))).Run(restarted);
            Assert.True(Event(PublicationEventKind.Succeeded).Match(Succ: _ => false, Fail: _ => true));
            Assert.True(Event(PublicationEventKind.StartRequested, "service-a").Match(Succ: _ => false, Fail: _ => true));
            Assert.True(Event(PublicationEventKind.CopyStarted, "product-b").Match(Succ: _ => false, Fail: _ => true));
            foreach (var resource in new[] { "service-a", "product-b" })
            {
                Success(Event(PublicationEventKind.CopyStarted, resource));
                Success(Event(PublicationEventKind.CopyVerified, resource));
            }
            Assert.True(Event(PublicationEventKind.StartRequested, "service-a").IsFail);
            Assert.True(Event(PublicationEventKind.ConfigurationConfirmed).IsFail);
            var handoff = Success(Event(PublicationEventKind.ConfigurationHandoffStarted)).Attempt;
            Assert.True(handoff.OwnerConfigurationMayHaveChanged);
            Assert.False(handoff.StartupMayHaveOccurred);
            Assert.True(Event(PublicationEventKind.CancelledBeforeStartup).IsFail);
            Success(Event(PublicationEventKind.ConfigurationConfirmed));
            var started = Success(Event(PublicationEventKind.StartRequested, "service-a")).Attempt;
            Assert.True(started.StartupMayHaveOccurred);
            Assert.Equal(started, Read());
            Assert.True(Event(PublicationEventKind.FailedBeforeStartup).Match(Succ: _ => false, Fail: _ => true));
            Assert.True(Event(PublicationEventKind.CancelledBeforeStartup).Match(Succ: _ => false, Fail: _ => true));
            Assert.True(Event(PublicationEventKind.RecoveryStarted).Match(Succ: _ => false, Fail: _ => true));
            Assert.True(Event(PublicationEventKind.StartRequested, "product-b").Match(Succ: _ => false, Fail: _ => true));
            Assert.True(Success(Event(PublicationEventKind.InterventionRequired)).Attempt.InterventionRequired);
            Assert.True(Read().InterventionRequired);
            Assert.True(OpenPublicationAttempt.Get(new(JournalStage())).Run(runtime).Match(Succ: _ => false, Fail: _ => true));
            Assert.True(Event(PublicationEventKind.RecoveryVerified).Match(Succ: _ => false, Fail: _ => true));
            Assert.Empty(opened.CurrentState.Events); // source snapshot unchanged
        }
        finally { directory.Delete(true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Publication_attempt_accepts_complete_sequence_or_verified_prestartup_recovery(bool recover)
    {
        var stage = JournalStage();
        var manifest = Success(PublicationAttemptManifest.Transform(new(stage.Plan.Bindings, stage.Preparation, false, true)));
        var id = Success(PublicationAttemptId.Transform(new(Guid.NewGuid())));
        var now = DateTimeOffset.UtcNow;
        var attempt = Success(PublicationAttempt.Transform(new(id, manifest, now, [])));
        var original = attempt;
        void Event(PublicationEventKind kind, string? resource = null)
        {
            var e = Success(PublicationEvent.Transform(new(kind, resource is null ? Option<ApplicationResourceReference>.None :
                LanguageExt.Prelude.Some(Success(ApplicationResourceReference.Transform(new(resource)))), now)));
            attempt = Success(attempt.Update(state => state with
            {
                Events = LanguageExt.Prelude.Seq<PublicationEvent>(state.Events.Append(e).ToArray())
            }));
        }
        foreach (var resource in new[] { "service-a", "product-b" })
        {
            Event(PublicationEventKind.CopyStarted, resource);
            Event(PublicationEventKind.CopyVerified, resource);
        }
        if (recover)
        {
            Event(PublicationEventKind.CancelledBeforeStartup);
            Event(PublicationEventKind.RecoveryStarted);
            Event(PublicationEventKind.RecoveryVerified);
            Assert.True(attempt.RecoveryVerified);
            Assert.False(attempt.StartupMayHaveOccurred);
        }
        else
        {
            Event(PublicationEventKind.ConfigurationHandoffStarted);
            Event(PublicationEventKind.ConfigurationConfirmed);
            foreach (var resource in new[] { "service-a", "product-b" })
            {
                Event(PublicationEventKind.StartRequested, resource);
                Event(PublicationEventKind.HealthVerified, resource);
            }
            Event(PublicationEventKind.WorkspaceCleanupStarted);
            Event(PublicationEventKind.WorkspaceCleanupVerified);
            Event(PublicationEventKind.Succeeded);
            Assert.True(attempt.Succeeded);
        }
        Assert.Empty(original.CurrentState.Events);
        var other = Success(PublicationAttempt.Transform(new(Success(PublicationAttemptId.Transform(new(Guid.NewGuid()))), manifest, now, [])));
        Assert.True(PublicationAttempt.Evolve(attempt.CurrentState, other.CurrentState).Match(Succ: _ => false, Fail: _ => true));
        Assert.True(PublicationAttempt.Evolve(attempt.CurrentState, original.CurrentState).Match(Succ: _ => false, Fail: _ => true));
    }

    [Fact]
    public void Journal_listing_discovers_unresolved_attempt_without_mutation_or_source_access()
    {
        var root = Directory.CreateTempSubdirectory("publisher-journal-list-");
        try
        {
            var journalRoot = Path.Combine(root.FullName, "journal");
            var store = new FilePublicationJournal(journalRoot);
            var listing = ListPublicationAttempts.Get(new());
            Assert.Empty(Success(listing.Run(store.CreateListingAlgebra())).Attempts);
            Assert.False(Directory.Exists(journalRoot));
            var attempt = Success(OpenPublicationAttempt.Get(new(JournalStage())).Run(store.CreateAlgebra())).Attempt;
            var list = Success(listing.Run(new FilePublicationJournal(journalRoot).CreateListingAlgebra())).Attempts;
            Assert.Equal(attempt, Assert.Single(list));
            Assert.False(list[0].Succeeded);
            var files = Directory.EnumerateFiles(journalRoot, "attempt-*.json").ToArray();
            var original = File.ReadAllBytes(Assert.Single(files));
            using var output = new StringWriter();
            using var error = new StringWriter();
            Assert.Equal(0, Publisher.Hosting.CommandLine.Run(["publication", "list"], output, error, root.FullName));
            Assert.Contains(attempt.CurrentState.Id.Value.ToString("D"), output.ToString());
            Assert.Contains("Unresolved", output.ToString());
            Assert.Equal(0, Publisher.Hosting.CommandLine.Run(["publication", "status", attempt.CurrentState.Id.Value.ToString("D")],
                output, error, root.FullName));
            Assert.Contains("Another publication is blocked", output.ToString());
            Assert.Contains(attempt.CurrentState.Manifest.Preparation.Workspace.Directory.Value, output.ToString());
            Assert.Equal(original, File.ReadAllBytes(files[0]));
            File.WriteAllText(files[0], "{}");
            Assert.True(listing.Run(store.CreateListingAlgebra()).IsFail);
            Assert.Equal(2, Publisher.Hosting.CommandLine.Run(["publication", "list"], output, error, root.FullName));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void Journal_admission_allows_new_attempt_only_after_verified_prestartup_recovery()
    {
        var directory = Directory.CreateTempSubdirectory("publisher-admission-");
        try
        {
            var runtime = new FilePublicationJournal(Path.Combine(directory.FullName, "journal")).CreateAlgebra();
            var priorStage = JournalStage();
            var first = Success(OpenPublicationAttempt.Get(new(priorStage)).Run(runtime)).Attempt;
            var id = first.CurrentState.Id;
            Assert.True(OpenPublicationAttempt.Get(new(JournalStage())).Run(runtime).Match(Succ: _ => false, Fail: _ => true));
            var failed = Success(RecordPublicationEvent.Get(new(id, PublicationEventKind.FailedBeforeStartup,
                Option<ApplicationResourceReference>.None)).Run(runtime)).Attempt;
            var recovering = Success(RecordPublicationEvent.Get(new(id, PublicationEventKind.RecoveryStarted,
                Option<ApplicationResourceReference>.None)).Run(runtime)).Attempt;
            Assert.False(runtime.TryAdvance(first, failed).Run()); // stale writer
            Assert.True(OpenPublicationAttempt.Get(new(JournalStage())).Run(runtime).Match(Succ: _ => false, Fail: _ => true));
            Success(RecordPublicationEvent.Get(new(id, PublicationEventKind.RecoveryVerified,
                Option<ApplicationResourceReference>.None)).Run(runtime));
            Assert.True(OpenPublicationAttempt.Get(new(priorStage)).Run(runtime).IsFail);
            var next = Success(OpenPublicationAttempt.Get(new(JournalStage())).Run(runtime)).Attempt;
            Assert.NotEqual(id, next.CurrentState.Id);
            Assert.Empty(next.CurrentState.Events);
        }
        finally { directory.Delete(true); }
    }

    [Theory]
    [InlineData("success")]
    [InlineData("preflight")]
    [InlineData("copy")]
    [InlineData("start")]
    [InlineData("health")]
    [InlineData("cancel")]
    [InlineData("recovery")]
    [InlineData("journal")]
    [InlineData("cleanup")]
    [InlineData("late-health")]
    [InlineData("cancel-after-start")]
    [InlineData("journal-before-copy")]
    [InlineData("configuration")]
    public void Executor_journals_before_effects_and_preserves_uncertainty(string scenario)
    {
        var root = Directory.CreateTempSubdirectory("publisher-execution-");
        try
        {
            var journal = new FilePublicationJournal(Path.Combine(root.FullName, "journal")).CreateAlgebra();
            PublicationAttemptId? id = null;
            var writes = new PublicationJournalAlgebra(journal.NewId, journal.Now,
                a => journal.TryCreate(a).Map(written => { if (written) id = a.CurrentState.Id; return written; }),
                journal.Find,
                (old, next) => (scenario == "journal" && next.LastRecordedPhase == "CopyVerified") ||
                    (scenario == "journal-before-copy" && next.LastRecordedPhase == "CopyStarted")
                    ? IO.lift(() => false) : journal.TryAdvance(old, next));
            var effects = new List<string>();
            string Phase() => Success(GetPublicationAttempt.Get(new(id!)).Run(journal)).Attempt.LastRecordedPhase;
            IO<Unit> Effect(string name, string required, bool fail = false) => IO.lift(() =>
            {
                Assert.Equal(required, Phase());
                effects.Add(name);
                if (fail) throw new InvalidOperationException("synthetic secret should not appear");
                return LanguageExt.Prelude.unit;
            });
            var stage = JournalStage();
            var runtime = new InstallationExecutionAlgebra(writes,
                _ => IO.lift(() =>
                {
                    effects.Add("preflight");
                    if (scenario == "preflight") throw new InvalidOperationException("fixture preflight failed");
                    return LanguageExt.Prelude.unit;
                }),
                (a, _) => Effect("copy:" + a.Application.Resource.Value, "CopyStarted", scenario is "copy" or "recovery"),
                a => Effect("start:" + a.Application.Resource.Value, "StartRequested", scenario == "start"),
                a => IO.lift(() =>
                {
                    Assert.Contains(Phase(), new[] { "StartRequested", "HealthVerified", "WorkspaceCleanupVerified", "WorkspaceCleanupWarning" });
                    effects.Add("health:" + a.Application.Resource.Value);
                    if (scenario == "health" || (scenario == "late-health" && effects.Count(e => e.StartsWith("health:")) == 3)) throw new InvalidOperationException("synthetic secret should not appear");
                    return LanguageExt.Prelude.unit;
                }),
                _ => Effect("recover", "RecoveryStarted", scenario == "recovery"),
                _ => Effect("cleanup", "WorkspaceCleanupStarted", scenario == "cleanup"),
                () => IO.lift(() => scenario == "cancel" || (scenario == "cancel-after-start" && effects.Any(e => e.StartsWith("start:")))),
                _ => Effect("configuration", "ConfigurationHandoffStarted", scenario == "configuration"));
            var execution = ExecuteInitialInstallation.Get(new(stage));
            Assert.Empty(effects);
            var result = execution.Run(runtime);
            if (scenario == "preflight")
            {
                Assert.True(result.IsFail);
                Assert.Null(id);
                Assert.Equal(new[] { "preflight" }, effects);
                return;
            }
            var recorded = Success(GetPublicationAttempt.Get(new(id!)).Run(journal)).Attempt;
            if (scenario is "success" or "cleanup")
            {
                Assert.True(Success(result).Attempt.Succeeded);
                Assert.Equal("Succeeded", recorded.LastRecordedPhase);
                Assert.Equal(scenario == "cleanup", recorded.CleanupUnverified);
                Assert.Equal(new[] { "preflight", "copy:service-a", "copy:product-b", "configuration", "start:service-a", "health:service-a",
                    "start:product-b", "health:product-b", "health:service-a", "health:product-b", "cleanup",
                    "health:service-a", "health:product-b" }, effects);
                if (scenario == "cleanup")
                    Assert.DoesNotContain(recorded.CurrentState.Events, e => e.Kind == PublicationEventKind.WorkspaceCleanupVerified);
            }
            else
            {
                Assert.True(result.IsFail);
                Assert.DoesNotContain("synthetic secret", result.Match(Succ: _ => "", Fail: e => e.ToString()));
                Assert.False(recorded.Succeeded);
                if (scenario is "copy" or "cancel") Assert.True(recorded.RecoveryVerified);
                else if (scenario == "journal-before-copy")
                {
                    Assert.Equal("Opened", recorded.LastRecordedPhase);
                    Assert.Equal(new[] { "preflight" }, effects);
                }
                else if (scenario == "journal")
                {
                    Assert.Equal("CopyStarted", recorded.LastRecordedPhase);
                    Assert.Equal(new[] { "preflight", "copy:service-a" }, effects);
                }
                else Assert.True(recorded.InterventionRequired);
                if (scenario is "start" or "health" or "cleanup" or "late-health" or "cancel-after-start" or "configuration") Assert.DoesNotContain("recover", effects);
                if (scenario is "copy" or "cancel" or "recovery" or "journal" or "journal-before-copy" or "configuration")
                    Assert.DoesNotContain(effects, e => e.StartsWith("start:", StringComparison.Ordinal));
            }
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Manual_publication_does_not_start_or_certify_health_and_preserves_uncertain_failures(bool failCopy)
    {
        var root = Directory.CreateTempSubdirectory("publisher-manual-journal-");
        try
        {
            var journal = new FilePublicationJournal(Path.Combine(root.FullName, "journal")).CreateAlgebra();
            PublicationAttemptId? id = null;
            var tracked = new PublicationJournalAlgebra(journal.NewId, journal.Now,
                a => journal.TryCreate(a).Map(written => { if (written) id = a.CurrentState.Id; return written; }),
                journal.Find, journal.TryAdvance);
            var effects = new List<string>();
            IO<Unit> Effect(string name) => IO.lift(() =>
            {
                effects.Add(name);
                if (name == "copy" && failCopy) throw new IOException("fixture");
                return LanguageExt.Prelude.unit;
            });
            var runtime = new InstallationExecutionAlgebra(tracked, _ => Effect("preflight"), (_, _) => Effect("copy"),
                _ => Effect("start"), _ => Effect("health"), _ => Effect("recover"), _ => Effect("cleanup"),
                () => IO.lift(() => false));
            var stage = JournalStage(manual: true);
            var result = ExecuteInitialInstallation.Get(new(stage)).Run(runtime);
            Assert.NotNull(id);
            var recorded = Success(GetPublicationAttempt.Get(new(id!)).Run(journal)).Attempt;
            Assert.True(recorded.CurrentState.Manifest.IisStatusAbsolved);
            Assert.False(recorded.Succeeded);
            Assert.DoesNotContain("start", effects);
            Assert.DoesNotContain("health", effects);
            Assert.DoesNotContain("recover", effects);
            Assert.True(recorded.StartupMayHaveOccurred);
            if (failCopy)
            {
                Assert.True(result.IsFail);
                Assert.True(recorded.InterventionRequired);
            }
            else
            {
                Assert.Equal(recorded, Success(result).Attempt);
                Assert.True(recorded.FilesPublished);
                Assert.Equal(new[] { "preflight", "copy", "copy", "cleanup" }, effects);
            }
            Assert.True(OpenPublicationAttempt.Get(new(JournalStage(manual: true))).Run(journal).IsFail);
        }
        finally { root.Delete(true); }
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
