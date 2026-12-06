using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.RegressionTests;

public sealed partial class DifferentialPlanningTests
{
    private const string IdentityPin = "9bcf4920569808c755bc2ddf142e82914676bea1";
    private const string AccountsPin = "8d3842f287e0c5cbf64f873097f38ca1f7625636";
    // Explicitly requested account-service main commit; not currently pinned by either composition.
    private const string RequestedAccountsPin = "a2eef3080964cf2c678e070295043894910aaa9d";
    private const string FoldersPin = "7b3c2585acb01eabb178e8097a1fa01bb0926a39";
    private const string LandingPin = "f02e21db7c1e5d8330f9af09d0e4cf9c2d06295a";
    private const string ManagementPin = "7e20c059d5281ff2b9aef827ca0e934e6b86e0e6";
    private static readonly string Digest = new('a', 64);
    private static readonly string OtherDigest = new('b', 64);
    private static readonly string CompositionCommit = new('c', 40);
    private static readonly string OtherCompositionCommit = new('d', 40);

    // The five pins are from the two effective main trees on 2026-12-03.
    // The synthetic composition tags, journal, paths and IIS evidence below
    // are fixture data; no real IIS host or SERVIU database is contacted.
    private sealed record Owner(string Resource, string Path, string Project, string Repository,
        string Commit, string Health, string[] Waits);

    private static readonly Owner[] Shared =
    [
        new("identities-hosting", "services/identity-service",
            "src/Identities.Hosting/Identities.Hosting.csproj",
            "atom-dev-serviu/identity-service", IdentityPin, "/readyz", []),
        new("accounts-hosting", "services/account-service",
            "src/Accounts.Hosting/Accounts.Hosting.csproj",
            "atom-dev-serviu/account-service", AccountsPin, "/readyz", ["identities-hosting"]),
        new("folders-hosting", "services/folder-service-v2",
            "src/Folders.Hosting/Folders.Hosting.csproj",
            "atom-dev-serviu/folder-service-v2", FoldersPin, "/healthz", []),
        new("landing-hosting", "products/landing-product",
            "src/Landing.Hosting/Landing.Hosting.csproj",
            "atom-dev-serviu/landing-product", LandingPin, "/healthz",
            ["identities-hosting", "accounts-hosting", "folders-hosting"])
    ];

    private static readonly Owner Management = new("account-management-hosting",
        "products/account-management-product",
        "src/AccountManagement.Hosting/AccountManagement.Hosting.csproj",
        "atom-dev-serviu/account-management-product", ManagementPin, "/healthz", ["landing-hosting"]);

    private static T Require<T>(Fin<T> result) =>
        result.Match(Succ: x => x, Fail: e => throw new InvalidOperationException(e.ToString()));

    private static VersionedComposition Versioned(bool includeManagement, string? accountsPin = null)
    {
        var owners = includeManagement ? Shared.Append(Management).ToArray() : Shared;
        var rootRepository = Require(RepositoryReference.Transform(new(includeManagement
            ? "atom-dev-serviu/account-management-composition"
            : "atom-dev-serviu/landing-composition")));
        var tag = Require(PublicationTag.Transform(new("v0.1")));
        var sha = includeManagement ? OtherCompositionCommit : CompositionCommit;
        var version = Require(ResolvedPublicationTag.Transform(new(rootRepository, tag,
            [new("v0.1", sha, null)])));

        var apps = owners.Select(x => new ApplicationDeclaration(x.Resource,
            x.Path + "/" + x.Project, x.Health, x.Waits.ToImmutableArray(),
            ImmutableArray<string>.Empty)).ToImmutableArray();
        var links = owners.Select(x => new GitlinkObservation(x.Path, x.Repository,
            x.Resource == "accounts-hosting" ? accountsPin ?? x.Commit : x.Commit,
            x.Resource == "accounts-hosting" ? accountsPin ?? x.Commit : x.Commit,
            true)).ToImmutableArray();
        var tags = owners.Select(x => new ParticipantTagObservation(x.Path,
            x.Resource == "accounts-hosting" && accountsPin is not null ? "v0.2" : "v0.1",
            x.Resource == "accounts-hosting" ? accountsPin ?? x.Commit : x.Commit,
            x.Resource == "accounts-hosting" ? accountsPin ?? x.Commit : x.Commit)).ToImmutableArray();
        var observation = new VerifiedCompositionObservation(sha, sha,
            new AppHostObservation(apps), links, tags);
        return Require(VersionedComposition.Transform(new(version, observation)));
    }

    private static string Site(string resource) => "synthetic-" + resource;
    private static string Pool(string resource) => "pool-" + resource;
    private static string Destination(string resource) => @"C:\PublisherFixture\" + resource;
    private static int Port(string resource) => resource switch
    {
        "identities-hosting" => 28001,
        "accounts-hosting" => 28002,
        "folders-hosting" => 28003,
        "landing-hosting" => 28004,
        "account-management-hosting" => 28005,
        _ => throw new InvalidOperationException("Unexpected fixture resource.")
    };

    private static DeploymentBindingSet Bindings(VersionedComposition composition, string profileName,
        string? installationRoot = null)
    {
        var profile = Require(ProfileName.Transform(new(profileName)));
        var bindings = composition.Topology.Applications.Select(a =>
            Require(DeploymentBinding.Transform(new(profile, DeploymentEnvironment.Staging,
                a.Resource,
                Require(IisApplicationReference.Transform(new(Site(a.Resource.Value), "/"))),
                Require(ApplicationBaseAddress.Transform(new("http://127.0.0.1:" + Port(a.Resource.Value) + "/"))),
                Require(WindowsInstallDirectory.Transform(new(installationRoot is null
                    ? Destination(a.Resource.Value) : Path.Combine(installationRoot, a.Resource.Value)))),
                Require(IisApplicationPoolReference.Transform(new(Pool(a.Resource.Value))))))))
            .ToImmutableArray();
        return Require(DeploymentBindingSet.Transform(new(profile, DeploymentEnvironment.Staging,
            composition.Topology, bindings)));
    }

    private static IisEnvironmentObservation Iis(DeploymentBindingSet set,
        bool newDestinationEmpty = true, bool allEmpty = false)
    {
        var targets = set.Bindings.Select(b =>
        {
            var root = Site(b.Resource.Value) + "/";
            var empty = allEmpty || b.Resource.Value == Management.Resource && newDestinationEmpty;
            return new IisTargetObservation(b.Resource.Value, root, root, b.Destination.Value,
                b.Pool.Value, true, empty, false, 2_000_000,
                [root]);
        }).ToImmutableArray();
        var directories = set.Bindings.Select(b =>
            new IisVirtualDirectoryObservation(Site(b.Resource.Value) + "/", b.Destination.Value))
            .ToImmutableArray();
        return new IisEnvironmentObservation(true, targets, directories);
    }

    private static ImmutableArray<ArtifactFileObservation> Files() =>
    [
        new("web.config", Digest, 100),
        new("synthetic.dll", Digest, 300),
        new("synthetic.deps.json", Digest, 200),
        new("synthetic.runtimeconfig.json", Digest, 100),
        new("appsettings.Staging.json", Digest, 2)
    ];

    private static PublicationAttempt SuccessfulLanding(VersionedComposition landing,
        DeploymentBindingSet bindings, ImmutableArray<ArtifactFileObservation>? installedFiles = null)
    {
        var workspacePath = Path.Combine(Path.GetTempPath(),
            "publisher-cut02-" + Guid.NewGuid().ToString("N"));
        var source = new VerifiedCompositionObservation(landing.Version.TagObject.Value,
            landing.Version.TargetObject.Value,
            new AppHostObservation(landing.Topology.Applications.Select(a =>
                new ApplicationDeclaration(a.Resource.Value, a.Project.Value, a.Health.Value,
                    a.ApplicationWaits.Select(x => x.Value).ToImmutableArray(),
                    a.InfrastructureWaits.Select(x => x.Value).ToImmutableArray())).ToImmutableArray()),
            landing.Sources.Select(x => new GitlinkObservation(x.Path.Value,
                x.Repository.Value, x.Commit.Value, x.Commit.Value, x.Direct)).ToImmutableArray(),
            landing.Participants.Select(x => new ParticipantTagObservation(x.Source.Path.Value,
                x.Tag.Value, x.TagObject.Value, x.Source.Commit.Value)).ToImmutableArray());
        var workspace = Require(PreparationWorkspace.Transform(new(landing.Version,
            new SourceWorkspaceObservation(Guid.NewGuid(), workspacePath, source))));
        var artifacts = landing.Topology.Applications.Select(app =>
            Require(PreparedApplication.Transform(new(workspace, app,
                DeploymentEnvironment.Staging,
                new ArtifactObservation(app.Resource.Value,
                    Path.Combine(workspacePath, "artifacts", app.Resource.Value),
                    DeploymentEnvironment.Staging.Value, installedFiles ?? Files())))))
            .ToImmutableArray();
        var preparation = Require(PreparedComposition.Transform(new(workspace,
            DeploymentEnvironment.Staging, artifacts)));
        var manifest = Require(PublicationAttemptManifest.Transform(new(bindings, preparation,
            IisStatusAbsolved: false, ConfigurationHandoffRequired: true)));
        var now = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        var events = ImmutableArray.CreateBuilder<PublicationEvent>();
        void Record(PublicationEventKind kind, ApplicationResourceReference? resource = null)
        {
            var option = resource is null
                ? Option<ApplicationResourceReference>.None
                : LanguageExt.Prelude.Some(resource);
            events.Add(Require(PublicationEvent.Transform(new(kind, option,
                now.AddSeconds(events.Count + 1)))));
        }

        foreach (var resource in landing.Topology.StartupOrder)
        {
            Record(PublicationEventKind.CopyStarted, resource);
            Record(PublicationEventKind.CopyVerified, resource);
        }
        Record(PublicationEventKind.ConfigurationHandoffStarted);
        Record(PublicationEventKind.ConfigurationConfirmed);
        foreach (var resource in landing.Topology.StartupOrder)
        {
            Record(PublicationEventKind.StartRequested, resource);
            Record(PublicationEventKind.HealthVerified, resource);
        }
        Record(PublicationEventKind.WorkspaceCleanupStarted);
        Record(PublicationEventKind.WorkspaceCleanupVerified);
        Record(PublicationEventKind.Succeeded);
        return Require(PublicationAttempt.Transform(new(
            Require(PublicationAttemptId.Transform(new(Guid.NewGuid()))),
            manifest, now, events.ToImmutable())));
    }

    private static ImmutableArray<ObservedInstalledApplication> Observed(PublicationAttempt prior) =>
        prior.CurrentState.Manifest.Preparation.Applications
            .Select(a => new ObservedInstalledApplication(a.Application.Resource.Value,
                a.Manifest.Files.Select(f =>
                    new ArtifactFileObservation(f.RelativePath, f.Sha256, f.Length)).ToImmutableArray(),
                OperationalConfigurationPresent: true, Healthy: true))
            .ToImmutableArray();

    private static (VersionedComposition Objective, DeploymentBindingSet Bindings,
        PublicationAttempt Prior, ImmutableArray<ObservedInstalledApplication> Observed) Scenario(
            string? replacementAccountsCommit = null)
    {
        var landing = Versioned(false);
        var before = Bindings(landing, "landing");
        var prior = SuccessfulLanding(landing, before);
        var objective = Versioned(true, replacementAccountsCommit);
        var after = Bindings(objective, "management");
        return (objective, after, prior, Observed(prior));
    }

    private static DifferentialPublicationCandidate Evaluate(VersionedComposition objective,
        DeploymentBindingSet bindings, ImmutableArray<PublicationAttempt> history,
        ImmutableArray<ObservedInstalledApplication> observation,
        IisEnvironmentObservation? iis = null) =>
        Require(DifferentialPublicationCandidate.Transform(new(objective, bindings,
            history, iis ?? Iis(bindings), observation)));

    [Fact]
    public void Account_management_after_landing_conserves_four_pinned_owners_and_installs_only_the_new_product()
    {
        var fixture = Scenario();
        var plan = Evaluate(fixture.Objective, fixture.Bindings,
            [fixture.Prior], fixture.Observed);

        Assert.False(plan.HasBlocks);
        Assert.True(plan.RequiresChanges);
        Assert.Equal(4, plan.Decisions.Count(x => x.Operation == DifferentialOperationKind.Conserve));
        var onlyChange = Assert.Single(plan.Decisions.Where(x =>
            x.Operation == DifferentialOperationKind.Install));
        Assert.Equal("account-management-hosting", onlyChange.Application.Resource.Value);
        Assert.Null(onlyChange.PriorAttempt);
        Assert.Equal(ManagementPin, onlyChange.RequiredCommit);
        foreach (var conserved in plan.Decisions.Where(x => x.Operation == DifferentialOperationKind.Conserve))
        {
            Assert.Equal(fixture.Prior.CurrentState.Id, conserved.PriorAttempt);
            Assert.Equal(conserved.PriorCommit, conserved.RequiredCommit);
            Assert.Contains(fixture.Prior.CurrentState.Manifest.Bindings.Bindings,
                b => b.Resource.Value == conserved.Application.Resource.Value);
        }
    }

    [Fact]
    public void Installation_identity_is_independent_of_composition_and_profile()
    {
        var fixture = Scenario();
        var oldComposition = fixture.Prior.CurrentState.Manifest.Preparation.Workspace.Composition;
        var oldSet = fixture.Prior.CurrentState.Manifest.Bindings;
        foreach (var resource in oldComposition.Topology.StartupOrder)
        {
            var before = Require(InstallationIdentity.Transform(new(oldComposition,
                oldComposition.Topology.Applications.Single(a => a.Resource == resource),
                oldSet.Bindings.Single(b => b.Resource == resource))));
            var after = Require(InstallationIdentity.Transform(new(fixture.Objective,
                fixture.Objective.Topology.Applications.Single(a => a.Resource == resource),
                fixture.Bindings.Bindings.Single(b => b.Resource == resource))));
            Assert.Equal(before, after);
        }
    }

    [Fact]
    public void A_changed_owned_binary_blocks_instead_of_lying_about_conservation()
    {
        var fixture = Scenario();
        var changed = fixture.Observed.Select(a => a.Resource == "accounts-hosting"
            ? a with
            {
                ManagedFiles = a.ManagedFiles.Select(f => f.RelativePath == "synthetic.dll"
                    ? f with { Sha256 = OtherDigest } : f).ToImmutableArray()
            } : a).ToImmutableArray();
        var plan = Evaluate(fixture.Objective, fixture.Bindings, [fixture.Prior], changed);
        Assert.True(plan.HasBlocks);
        Assert.Equal(DifferentialOperationKind.Block, plan.Decisions.Single(d =>
            d.Application.Resource.Value == "accounts-hosting").Operation);
    }

    [Fact]
    public void Healthy_http_is_not_enough_without_operational_configuration_or_integrity()
    {
        var fixture = Scenario();
        var changed = fixture.Observed.Select(a => a.Resource == "landing-hosting"
            ? a with { OperationalConfigurationPresent = false } : a).ToImmutableArray();
        var plan = Evaluate(fixture.Objective, fixture.Bindings, [fixture.Prior], changed);
        Assert.True(plan.HasBlocks);
        Assert.Equal(DifferentialOperationKind.Block, plan.Decisions.Single(d =>
            d.Application.Resource.Value == "landing-hosting").Operation);
    }

    [Fact]
    public void Unknown_nonempty_destination_never_gets_adopted_automatically()
    {
        var fixture = Scenario();
        var plan = Evaluate(fixture.Objective, fixture.Bindings, [], [],
            Iis(fixture.Bindings, newDestinationEmpty: false));
        Assert.True(plan.HasBlocks);
        Assert.All(plan.Decisions, d => Assert.Equal(DifferentialOperationKind.Block, d.Operation));
    }

    [Fact]
    public void Requested_account_service_commit_requires_upgrade_review_instead_of_false_conservation()
    {
        // The actual Account Management composition still pins AccountsPin; this is a
        // synthetic counterfactual objective using the explicitly requested commit.
        // Its participant tag v0.2 is also synthetic: no owner tag has been certified.
        var fixture = Scenario(RequestedAccountsPin);
        var plan = Evaluate(fixture.Objective, fixture.Bindings, [fixture.Prior], fixture.Observed);
        Assert.True(plan.HasBlocks);
        var accounts = plan.Decisions.Single(d => d.Application.Resource.Value == "accounts-hosting");
        Assert.Equal(DifferentialOperationKind.Block, accounts.Operation);
        Assert.Equal(AccountsPin, accounts.PriorCommit);
        Assert.Equal(RequestedAccountsPin, accounts.RequiredCommit);
        Assert.Equal(3, plan.Decisions.Count(d => d.Operation == DifferentialOperationKind.Conserve));
        Assert.Equal(1, plan.Decisions.Count(d => d.Operation == DifferentialOperationKind.Install));
        Assert.Equal(1, plan.Decisions.Count(d => d.Operation == DifferentialOperationKind.Block));
        Assert.DoesNotContain(plan.Decisions, d => d.Operation == DifferentialOperationKind.Update);
    }
}
