using System.Collections.Immutable;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.RegressionTests;

// Reuses verified five-participant domain fixture; no live IIS or Github.
public sealed partial class DifferentialPlanningTests
{
    private static StandaloneInstallationPlan Standalone(VersionedComposition version) =>
        Require(StandaloneInstallationPlan.Transform(new(version, DeploymentEnvironment.Staging,
            Require(WindowsInstallDirectory.Transform(new(@"C:\StandaloneFixture"))),
            Require(LaboratoryPort.Transform(new(45100))))));

    private static StandaloneIisObservation StandaloneEvidence(
        StandaloneInstallationPlan requested, StandaloneInstallationPlan? alreadyInstalled = null)
    {
        var targets = requested.Targets.Select(target =>
        {
            var old = alreadyInstalled?.Targets.FirstOrDefault(t => t.SiteName == target.SiteName);
            if (old is null)
                return new StandaloneTargetObservation(target.SiteName, false, false, null, null,
                    false, false, false, false, false, true, null, null);
            int port = new Uri(old.Address.Value).Port;
            var recorded = new InstalledVersionObservation(1, old.Owner.Source.Repository.Value,
                old.Owner.Tag.Value, old.Owner.Source.Commit.Value,
                alreadyInstalled!.Composition.Version.Repository.Value,
                alreadyInstalled.Composition.Version.Tag.Value, true,
                Guid.NewGuid().ToString("N"));
            return new StandaloneTargetObservation(target.SiteName, true, true,
                old.Destination.Value, old.Pool.Value, true,
                port == new Uri(target.Address.Value).Port, true, false, false, false,
                recorded, null, true, true, true, true, true, port, "http");
        }).ToImmutableArray();
        return new StandaloneIisObservation(targets, true, true, true, true, true);
    }

    [Fact]
    public void Account_management_standalone_preserves_four_original_ports_and_assigns_only_new_port()
    {
        var landing = Standalone(Versioned(includeManagement: false));
        var requested = Standalone(Versioned(includeManagement: true));
        var first = StandaloneEvidence(requested, landing);
        Assert.Contains(first.Targets, t => t.SiteExists && !t.BindingMatches);
        var corrected = Require(StandaloneDifferentialCandidate.ReconcilePorts(requested, first));
        var observed = StandaloneEvidence(corrected, landing);
        var candidate = Require(StandaloneDifferentialCandidate.Transform(new(corrected, observed)));

        Assert.False(candidate.HasBlocks);
        Assert.True(candidate.RequiresChanges);
        Assert.False(candidate.AllCreation);
        Assert.Equal(4, candidate.Conserved.Count());
        Assert.Equal("account-management-product", Assert.Single(candidate.Selected).SiteName);
        Assert.Equal(45104, new Uri(Assert.Single(candidate.Selected).Address.Value).Port);

        foreach (var existing in landing.Targets)
        {
            var retained = corrected.Targets.Single(x => x.SiteName == existing.SiteName);
            Assert.Equal(existing.Destination, retained.Destination);
            Assert.Equal(existing.Pool, retained.Pool);
            Assert.Equal(existing.Address, retained.Address);
            Assert.Equal(existing.Owner.Source.Commit, retained.Owner.Source.Commit);
        }
        Assert.Contains(candidate.Decisions, x =>
            x.Operation == DifferentialOperationKind.Conserve &&
            x.Target.Owner.Source.Repository.Value == "atom-dev-serviu/identity-service");
    }

    [Fact]
    public void Standalone_differential_rejects_wrong_commit_missing_manifest_and_foreign_IIS_state()
    {
        var landing = Standalone(Versioned(includeManagement: false));
        var desired = Standalone(Versioned(includeManagement: true));
        var corrected = Require(StandaloneDifferentialCandidate.ReconcilePorts(desired,
            StandaloneEvidence(desired, landing)));
        var intact = StandaloneEvidence(corrected, landing);
        var accounts = intact.Targets.Single(x => x.SiteName == "account-service");
        var invalid = new[]
        {
            accounts with { InstalledVersion = accounts.InstalledVersion! with { Commit = new string('a', 40) } },
            accounts with { InstalledVersion = accounts.InstalledVersion! with { Version = "v9.0" } },
            accounts with { InstalledVersion = accounts.InstalledVersion! with { AttemptId = null } },
            accounts with { ManifestError = "The successful source journal is missing" },
            accounts with { DedicatedPool = false },
            accounts with { BindingMatches = false },
            accounts with { SiteAutoStart = false },
            accounts with { ObservedPort = 40000 },
            accounts with { NoForeignApplications = false }
        };
        foreach (var wrong in invalid)
        {
            var observation = intact with { Targets = intact.Targets.Select(x =>
                x.SiteName == accounts.SiteName ? wrong : x).ToImmutableArray() };
            var result = Require(StandaloneDifferentialCandidate.Transform(new(corrected, observation)));
            Assert.True(result.HasBlocks);
            Assert.Equal(DifferentialOperationKind.Block, result.Decisions
                .Single(x => x.Target.SiteName == "account-service").Operation);
        }
    }

    [Fact]
    public void Fresh_standalone_composition_keeps_original_consecutive_ports_and_old_create_behavior()
    {
        var fresh = Standalone(Versioned(includeManagement: true));
        var discovery = StandaloneEvidence(fresh);
        var reconciled = Require(StandaloneDifferentialCandidate.ReconcilePorts(fresh, discovery));
        Assert.Equal(fresh.Targets.Select(t => t.Address.Value),
            reconciled.Targets.Select(t => t.Address.Value));
        var candidate = Require(StandaloneDifferentialCandidate.Transform(new(reconciled, discovery)));
        Assert.True(candidate.AllCreation);
        Assert.Equal(5, candidate.Selected.Count());
        Assert.False(candidate.HasBlocks);
        var noChanges = Require(StandaloneDifferentialCandidate.Transform(new(
            Standalone(Versioned(includeManagement: false)),
            StandaloneEvidence(Standalone(Versioned(includeManagement: false)),
                Standalone(Versioned(includeManagement: false))))));
        Assert.True(noChanges.AllConserved);
        Assert.False(noChanges.RequiresChanges);
    }

    [Fact]
    public void Standalone_port_observations_are_unique_and_cannot_claim_foreign_sites()
    {
        var original = Standalone(Versioned(includeManagement: true));
        var first = original.Targets.First();
        var second = original.Targets.Skip(1).First();
        Assert.True(StandaloneInstallationPlan.Transform(new(original.Composition, original.Environment,
            original.Root, original.FirstPort, original.HttpsCertificate,
            [new(first.SiteName, 45101), new(second.SiteName, 45101)])).IsFail);
        Assert.True(StandaloneInstallationPlan.Transform(new(original.Composition, original.Environment,
            original.Root, original.FirstPort, original.HttpsCertificate,
            [new("foreign-owned-site", 60000)])).IsFail);
        var partial = StandaloneEvidence(original) with
        {
            Targets = StandaloneEvidence(original).Targets.RemoveAt(0)
        };
        Assert.True(StandaloneDifferentialCandidate.ReconcilePorts(original, partial).IsFail);
    }
}
