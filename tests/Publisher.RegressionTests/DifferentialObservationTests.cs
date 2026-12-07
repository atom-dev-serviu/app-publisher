using System.Collections.Immutable;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Planning.Features;

namespace Publisher.RegressionTests;

public sealed partial class DifferentialPlanningTests
{
    private static readonly (string Name, string Text)[] ActualFiles =
    [
        ("web.config", "<configuration><system.webServer /></configuration>"),
        ("synthetic.dll", "synthetic binary"),
        ("synthetic.deps.json", "{}"),
        ("synthetic.runtimeconfig.json", "{}"),
        ("appsettings.Staging.json", "{\"SyntheticSecret\":\"owner-managed-data\"}")
    ];

    private static ImmutableArray<ArtifactFileObservation> ActualManifest() =>
        ActualFiles.Select(f =>
        {
            var bytes = Encoding.UTF8.GetBytes(f.Text);
            return new ArtifactFileObservation(f.Name,
                Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.Length);
        }).ToImmutableArray();

    private static void WriteActualInstallation(DeploymentBindingSet bindings)
    {
        foreach (var binding in bindings.Bindings)
        {
            Directory.CreateDirectory(binding.Destination.Value);
            foreach (var (name, body) in ActualFiles)
                File.WriteAllText(Path.Combine(binding.Destination.Value, name), body);
        }
    }

    [Fact]
    public void Real_installed_files_match_recorded_manifest_and_changes_block_conservation()
    {
        if (!OperatingSystem.IsWindows()) return;
        string root = Path.Combine(Path.GetTempPath(), "publisher-observed-" + Guid.NewGuid().ToString("N"));
        try
        {
            var landing = Versioned(false);
            var before = Bindings(landing, "landing", root);
            var prior = SuccessfulLanding(landing, before, ActualManifest());
            WriteActualInstallation(before);
            var objective = Versioned(true);
            var next = Bindings(objective, "management", root);
            Directory.CreateDirectory(Path.Combine(root, Management.Resource));
            var inspectedUrls = new List<Uri>();
            var inspector = new InstalledApplicationInspector(url =>
            {
                inspectedUrls.Add(url);
                return true;
            });
            var evidence = inspector.Observe(objective, next, [prior]).Run();
            Assert.Equal(4, evidence.Length);
            Assert.Equal(4, inspectedUrls.Count);
            Assert.Contains(inspectedUrls, u => u.AbsoluteUri == "http://127.0.0.1:28002/readyz");
            var plan = Evaluate(objective, next, [prior], evidence, Iis(next));
            Assert.Equal(4, plan.Decisions.Count(d => d.Operation == DifferentialOperationKind.Conserve));
            Assert.Equal(1, plan.Decisions.Count(d => d.Operation == DifferentialOperationKind.Install));

            // Effective owner configuration can change without entering the journal
            // or affecting the hash of an application-owned binary.
            var settings = Path.Combine(root, "accounts-hosting", "appsettings.Staging.json");
            File.WriteAllText(settings, "{\"SyntheticSecret\":\"different-owner-value\"}");
            evidence = inspector.Observe(objective, next, [prior]).Run();
            Assert.Equal(DifferentialOperationKind.Conserve, Evaluate(objective, next, [prior], evidence, Iis(next))
                .Decisions.Single(d => d.Application.Resource.Value == "accounts-hosting").Operation);
            Assert.DoesNotContain(evidence.Single(e => e.Resource == "accounts-hosting").ManagedFiles,
                f => f.RelativePath.StartsWith("appsettings.", StringComparison.OrdinalIgnoreCase));

            // A changed managed binary cannot be described as a harmless Conserve.
            var binary = Path.Combine(root, "accounts-hosting", "synthetic.dll");
            File.WriteAllText(binary, "mutated");
            evidence = inspector.Observe(objective, next, [prior]).Run();
            Assert.Equal(DifferentialOperationKind.Block, Evaluate(objective, next, [prior], evidence, Iis(next))
                .Decisions.Single(d => d.Application.Resource.Value == "accounts-hosting").Operation);
            File.WriteAllText(binary, ActualFiles.Single(f => f.Name == "synthetic.dll").Text);

            // Foreign files are never opened or accepted as managed content.
            string foreign = Path.Combine(root, "accounts-hosting", "unrecognized.dll");
            File.WriteAllText(foreign, "untrusted");
            evidence = inspector.Observe(objective, next, [prior]).Run();
            Assert.True(evidence.Single(e => e.Resource == "accounts-hosting").UnexpectedEntriesPresent);
            Assert.Equal(DifferentialOperationKind.Block, Evaluate(objective, next, [prior], evidence, Iis(next))
                .Decisions.Single(d => d.Application.Resource.Value == "accounts-hosting").Operation);
            File.Delete(foreign);

            File.Delete(settings);
            evidence = inspector.Observe(objective, next, [prior]).Run();
            Assert.False(evidence.Single(e => e.Resource == "accounts-hosting").OperationalConfigurationPresent);
            Assert.Equal(DifferentialOperationKind.Block, Evaluate(objective, next, [prior], evidence, Iis(next))
                .Decisions.Single(d => d.Application.Resource.Value == "accounts-hosting").Operation);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void The_live_health_probe_accepts_only_200_and_never_follows_redirects()
    {
        static bool Reply(string response)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var reply = Task.Run(() =>
            {
                using var peer = listener.AcceptTcpClient();
                peer.ReceiveTimeout = 5000;
                using var stream = peer.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                string? line;
                do { line = reader.ReadLine(); } while (!string.IsNullOrEmpty(line));
                var bytes = Encoding.ASCII.GetBytes(response);
                stream.Write(bytes);
                stream.Flush();
            });
            var healthy = InstalledApplicationInspector.ProbeHealth(new Uri($"http://127.0.0.1:{port}/readyz"));
            reply.GetAwaiter().GetResult();
            return healthy;
        }

        Assert.True(Reply("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
        Assert.False(Reply("HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1/other\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
    }

    [Fact]
    public void The_work_feature_composes_verified_sources_history_iis_and_observation_read_only()
    {
        var scenario = Scenario();
        var profileName = scenario.Bindings.Profile;
        var profile = Require(Profile.Transform(new(profileName,
            scenario.Objective.Version.Repository, [DeploymentEnvironment.Staging])));
        var runtime = new DifferentialReadOnlyFixture(profile, scenario.Objective, scenario.Bindings,
            [scenario.Prior], scenario.Observed);
        var result = PlanDifferentialPublication.Get(new(profileName, scenario.Objective.Version.Tag,
            DeploymentEnvironment.Staging)).Run(runtime);
        Assert.True(result.IsSucc);
        var plan = result.Match(Succ: x => x.Plan, Fail: e => throw new InvalidOperationException(e.ToString()));
        Assert.Equal(4, plan.Decisions.Count(d => d.Operation == DifferentialOperationKind.Conserve));
        Assert.Equal(1, plan.Decisions.Count(d => d.Operation == DifferentialOperationKind.Install));
        Assert.Equal(new[] { "tags", "source", "history", "iis", "installed" }, runtime.Effects);
    }

    private sealed class DifferentialReadOnlyFixture(Profile profile, VersionedComposition objective,
        DeploymentBindingSet bindings, ImmutableArray<PublicationAttempt> history,
        ImmutableArray<ObservedInstalledApplication> observed) : PlanDifferentialPublication.Algebra
    {
        public List<string> Effects { get; } = [];
        public IO<Option<Profile>> Find(ProfileName name) => IO.lift(() =>
            name == profile.Name ? LanguageExt.Prelude.Some(profile) : Option<Profile>.None);
        public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) => IO.lift(() =>
        {
            Effects.Add("tags");
            return ImmutableArray.Create(new RemoteTagObservation(objective.Version.Tag.Value,
                objective.Version.TagObject.Value, null));
        });
        public IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version) => IO.lift(() =>
        {
            Effects.Add("source");
            return new VerifiedCompositionObservation(objective.Version.TagObject.Value,
                objective.Version.TargetObject.Value,
                new AppHostObservation(objective.Topology.Applications.Select(a => new ApplicationDeclaration(
                    a.Resource.Value, a.Project.Value, a.Health.Value,
                    a.ApplicationWaits.Select(w => w.Value).ToImmutableArray(),
                    a.InfrastructureWaits.Select(w => w.Value).ToImmutableArray())).ToImmutableArray()),
                objective.Sources.Select(s => new GitlinkObservation(s.Path.Value, s.Repository.Value,
                    s.Commit.Value, s.Commit.Value, s.Direct)).ToImmutableArray(),
                objective.Participants.Select(p => new ParticipantTagObservation(p.Source.Path.Value,
                    p.Tag.Value, p.TagObject.Value, p.Source.Commit.Value)).ToImmutableArray());
        });
        public IO<ImmutableArray<DeploymentBinding>> List(ProfileName name, DeploymentEnvironment environment) =>
            IO.lift(() => bindings.Bindings.ToImmutableArray());
        public IO<ImmutableArray<PublicationAttempt>> List() => IO.lift(() =>
        {
            Effects.Add("history");
            return history;
        });
        public IO<IisEnvironmentObservation> ObserveIis(DeploymentBindingSet set) => IO.lift(() =>
        {
            Effects.Add("iis");
            return Iis(set);
        });
        public IO<ImmutableArray<ObservedInstalledApplication>> ObserveInstalled(VersionedComposition version,
            DeploymentBindingSet set, ImmutableArray<PublicationAttempt> attempts) => IO.lift(() =>
        {
            Effects.Add("installed");
            Assert.Equal(history, attempts);
            return observed;
        });
    }
}
