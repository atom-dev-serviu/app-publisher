using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Work.Sources;
using Publisher.Work.Standalone;
using Publisher.Work.Standalone.Features;
using Xunit;

namespace Publisher.StandaloneTests;

public sealed partial class StandaloneWindowsIisTests
{
    [Fact]
    public void Cross_composition_install_preserves_original_IIS_site_and_installs_only_new_owner()
    {
        if (Environment.GetEnvironmentVariable("APP_PUBLISHER_TEST_IIS_EXECUTION") != "true") return;
        Assert.True(OperatingSystem.IsWindows());
        Assert.Equal("true", Environment.GetEnvironmentVariable("GITHUB_ACTIONS"));
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var owner = "ci" + suffix;
        var oldRepository = owner + "/z-old-service";
        var newRepository = owner + "/a-new-service";
        var landingRepository = owner + "/landing-composition";
        var managementRepository = owner + "/account-management-composition";
        var sourceRoot = Path.Combine(Path.GetTempPath(), "publisher-standalone-diff-source-" + suffix);
        var root = Path.Combine(Environment.GetEnvironmentVariable("SystemDrive") + @"\",
            "inetpub", "publisher-standalone-diff-" + suffix);
        var originalPath = Path.Combine(sourceRoot, "old");
        var nextPath = Path.Combine(sourceRoot, "new");
        var landingPath = Path.Combine(sourceRoot, "landing");
        var managementPath = Path.Combine(sourceRoot, "management");
        var sources = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [oldRepository] = originalPath, [newRepository] = nextPath,
            [landingRepository] = landingPath, [managementRepository] = managementPath
        };
        Exception? failure = null;
        try
        {
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(sourceRoot);
            CreateDifferentialParticipant(originalPath, "ZOld");
            var localTools = PreparePortableNodeFixture(root);
            CreateDifferentialParticipant(nextPath, "ANew", localTools.NodeDirectory);
            var oldCommit = Git(originalPath, "rev-parse", "HEAD").Trim();
            var newCommit = Git(nextPath, "rev-parse", "HEAD").Trim();
            CreateDifferentialComposition(landingPath, [
                new("z-old", oldRepository, "ZOld", oldCommit)
            ]);
            CreateDifferentialComposition(managementPath, [
                new("z-old", oldRepository, "ZOld", oldCommit),
                new("a-new", newRepository, "ANew", newCommit)
            ]);
            var tag = Ok(PublicationTag.Transform(new("v0.1")));
            var firstPort = Ok(LaboratoryPort.Transform(new(Random.Shared.Next(49000, 59000))));
            var installedRoot = Ok(WindowsInstallDirectory.Transform(new(root)));
            var sourceAlgebra = new SourceDiscoveryAlgebra(
                repository => IO.lift(() => GitTagReader.ReadLocalRepository(sources[repository.Value])),
                version => IO.lift(() => TaggedCompositionInspector.InspectFixture(version, sources)));
            var inspected = new StandaloneInspectionAlgebra(sourceAlgebra,
                new StandaloneIisInspector().Observe);
            var initial = new InspectStandaloneInstallation.Request(
                Ok(RepositoryReference.Transform(new(landingRepository))), tag,
                DeploymentEnvironment.Staging, installedRoot, firstPort);
            var confirmation = new List<string[]>();
            var firstInstaller = new StandaloneIisInstaller(false, files =>
            {
                confirmation.Add(files.ToArray());
                foreach (var file in files) File.WriteAllText(file, "{}");
                return true;
            }, () => PreparationWorkspaceRegistry.ForFixture(sources));
            var firstExecution = new StandaloneExecutionAlgebra(inspected, firstInstaller.Install);
            var original = Ok(ExecuteStandaloneInstallation.Get(new(initial)).Run(firstExecution));
            Assert.NotEqual(Guid.Empty, original.AttemptId);
            var firstState = FileVerifiedInstallationLedger.Read(root);
            Assert.Single(firstState.Participants);
            Assert.Contains("z-old-service", firstState.Participants.Keys);
            var oldSite = "z-old-service";
            var oldDestination = Path.Combine(root, oldSite);
            var oldManifest = Path.Combine(oldDestination, "publisher.manifest.json");
            var oldAssembly = Path.Combine(oldDestination, "ZOld.Hosting.dll");
            Assert.True(File.Exists(oldAssembly));
            var originalManifestBytes = File.ReadAllBytes(oldManifest);
            var oldAssemblySha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(oldAssembly)));
            Assert.Single(confirmation);
            Assert.Single(confirmation[0]);
            Assert.Contains(oldSite, confirmation[0][0]);

            var next = new InspectStandaloneDifferentialInstallation.Request(
                Ok(RepositoryReference.Transform(new(managementRepository))), tag,
                DeploymentEnvironment.Staging, installedRoot, firstPort);
            var preview = Ok(InspectStandaloneDifferentialInstallation.Get(next).Run(inspected)).Candidate;
            Assert.False(preview.HasBlocks);
            Assert.Equal(oldSite, Assert.Single(preview.Conserved).SiteName);
            Assert.Equal("a-new-service", Assert.Single(preview.Selected).SiteName);
            Assert.Equal(firstPort.Value, new Uri(Assert.Single(preview.Conserved).Address.Value).Port);
            Assert.Equal(firstPort.Value + 1, new Uri(Assert.Single(preview.Selected).Address.Value).Port);

            // Simulate the legacy build-failure journal without creating a target.
            Guid interruptedId;
            using (var interrupted = StandalonePublicationJournal.Open(preview.Plan))
            {
                interruptedId = interrupted.Id;
                interrupted.Record("PreparationStarted");
                interrupted.Record("PinnedSourceAcquired");
                interrupted.Record("ArtifactRestoreStarted", "a-new-service");
                interrupted.Record("ArtifactBuildStarted", "a-new-service");
                interrupted.Record("InterventionRequired");
            }
            using (var admitted = StandalonePublicationJournal.Open(preview.Plan))
                Assert.NotEqual(interruptedId, admitted.Id);
            var recovery = new StandaloneReconciliationAlgebra(inspected,
                StandaloneIisInstaller.ReconcileBeforeProvisioning);
            var closed = Ok(ReconcileStandaloneAttempt.Get(new(next, interruptedId)).Run(recovery));
            Assert.Equal(interruptedId, closed.AttemptId);
            Assert.Equal(firstState.HeadId, FileVerifiedInstallationLedger.Read(root).HeadId);
            Assert.False(Directory.Exists(Path.Combine(root, "a-new-service")));
            Assert.Equal(originalManifestBytes, File.ReadAllBytes(oldManifest));
            using (var recovered = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, ".publisher", "attempts",
                "attempt-" + interruptedId.ToString("N") + ".json"))))
            {
                var history = recovered.RootElement.GetProperty("events");
                Assert.Equal("InterventionRequired", history[history.GetArrayLength() - 2].GetProperty("phase").GetString());
                Assert.Equal("ClosedWithoutInstallation", history[history.GetArrayLength() - 1].GetProperty("phase").GetString());
                Assert.True(StandaloneAttemptRecovery.HasValidClosure(recovered.RootElement));
            }
            Assert.True(ReconcileStandaloneAttempt.Get(new(next, interruptedId)).Run(recovery).IsFail);

            // Simulate an interrupted HTTP provisioning whose target directory
            // the owner has explicitly removed. Publisher must not remove it.
            Guid partialId;
            using (var partial = StandalonePublicationJournal.Open(preview.Plan))
            {
                partialId = partial.Id;
                partial.Record("PreparationStarted");
                partial.Record("PinnedSourceAcquired");
                partial.Record("ArtifactRestoreStarted", "a-new-service");
                partial.Record("ArtifactBuildStarted", "a-new-service");
                partial.Record("ArtifactPublishStarted", "a-new-service");
                partial.Record("ArtifactPrepared", "a-new-service");
                partial.Record("Prepared");
                partial.Record("ProvisioningStarted");
                partial.Record("InterventionRequired");
            }
            var partialPath = Path.Combine(root, "a-new-service");
            Directory.CreateDirectory(partialPath);
            File.WriteAllText(Path.Combine(partialPath, "owner-evidence.txt"), "fixture");
            Assert.True(ReconcileStandaloneAttempt.Get(new(next, partialId)).Run(recovery).IsFail);
            Assert.True(File.Exists(Path.Combine(partialPath, "owner-evidence.txt")));
            Directory.Delete(partialPath, recursive: true);
            Assert.Equal(partialId, Ok(ReconcileStandaloneAttempt.Get(new(next, partialId)).Run(recovery)).AttemptId);
            using (var recovered = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, ".publisher", "attempts",
                "attempt-" + partialId.ToString("N") + ".json"))))
            {
                Assert.True(StandaloneAttemptRecovery.HasValidClosure(recovered.RootElement));
                Assert.Equal("PublisherPreHandoffHttpResourcesAbsent",
                    recovered.RootElement.GetProperty("events").EnumerateArray().Last().GetProperty("verification").GetProperty("scope").GetString());
            }
            Assert.Equal(firstState.HeadId, FileVerifiedInstallationLedger.Read(root).HeadId);
            Assert.Equal(originalManifestBytes, File.ReadAllBytes(oldManifest));

            var diffInstaller = new StandaloneIisInstaller(false, files =>
            {
                confirmation.Add(files.ToArray());
                foreach (var file in files) File.WriteAllText(file, "{}");
                return true;
            }, () => PreparationWorkspaceRegistry.ForFixture(sources), tools: localTools);
            var diffExecution = new StandaloneExecutionAlgebra(inspected,
                diffInstaller.Install, diffInstaller.InstallDifferential, diffInstaller.VerifyConservedOnly);
            var outcome = Ok(ExecuteStandaloneDifferentialInstallation.Get(new(next)).Run(diffExecution));
            Assert.False(outcome.NoChangesRequired);
            Assert.True(outcome.AttemptId.IsSome);
            var newAttemptId = outcome.AttemptId.Match(Some: x => x, None: () => throw new InvalidOperationException("Missing attempt."));
            Assert.NotEqual(Guid.Empty, newAttemptId);
            var secondState = FileVerifiedInstallationLedger.Read(root);
            Assert.Equal(2, secondState.Participants.Count);
            Assert.NotEqual(firstState.HeadId, secondState.HeadId);
            Assert.Equal(firstState.Participants[oldSite], secondState.Participants[oldSite]);
            Assert.Equal(2, confirmation.Count);
            Assert.Single(confirmation[1]);
            Assert.Contains("a-new-service", confirmation[1][0]);
            Assert.Equal("portable-node-and-npm", File.ReadAllText(Path.Combine(root, "a-new-service", "frontend-proof.txt")));
            Assert.Equal(originalManifestBytes, File.ReadAllBytes(oldManifest));
            Assert.Equal(oldAssemblySha, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(oldAssembly))));

            var after = Ok(InspectStandaloneDifferentialInstallation.Get(next).Run(inspected)).Candidate;
            Assert.True(after.AllConserved);
            Assert.False(after.HasBlocks);
            Assert.Equal(2, after.Conserved.Count());
            Assert.Equal(firstPort.Value, new Uri(after.Conserved.Single(t => t.SiteName == oldSite).Address.Value).Port);
            var attemptsRoot = Path.Combine(root, ".publisher", "attempts");
            using var journal = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(attemptsRoot,
                "attempt-" + newAttemptId.ToString("N") + ".json")));
            var events = journal.RootElement.GetProperty("events");
            Assert.Equal("Succeeded", events[events.GetArrayLength() - 1].GetProperty("phase").GetString());
            Assert.Contains(events.EnumerateArray(),
                e => e.GetProperty("phase").GetString() == "ConservedVerified" &&
                    e.GetProperty("target").GetString() == oldSite);
            Assert.DoesNotContain(events.EnumerateArray(),
                e => e.GetProperty("phase").GetString() == "CopyStarted" &&
                    e.GetProperty("target").GetString() == oldSite);
            var attemptsBefore = Directory.GetFiles(attemptsRoot, "attempt-*.json").Length;
            var noChanges = Ok(ExecuteStandaloneDifferentialInstallation.Get(new(next)).Run(diffExecution));
            Assert.True(noChanges.NoChangesRequired);
            Assert.True(noChanges.AttemptId.IsNone);
            Assert.Equal(attemptsBefore, Directory.GetFiles(attemptsRoot, "attempt-*.json").Length);
            Assert.Equal(secondState.HeadId, FileVerifiedInstallationLedger.Read(root).HeadId);
            Assert.Equal(2, confirmation.Count);

            // Simulate a lost *latest* ledger append in this synthetic fixture.
            // The first immutable node and both successful journals remain.
            var stateDirectory = Path.Combine(root, ".publisher", "states");
            var nodes = Directory.GetFiles(stateDirectory, "*.current-state.json")
                .OrderBy(Path.GetFileName, StringComparer.Ordinal).ToArray();
            Assert.Equal(2, nodes.Length);
            var originalNode = File.ReadAllBytes(nodes[0]);
            File.Delete(nodes[1]);
            Assert.True(ExecuteStandaloneDifferentialInstallation.Get(new(next)).Run(diffExecution).IsFail);
            var ledgerRecovery = new StandaloneReconciliationAlgebra(inspected,
                StandaloneIisInstaller.ReconcileBeforeProvisioning, StandaloneIisInstaller.ReconcileLedger);
            var repaired = Ok(ReconcileStandaloneLedger.Get(new(next)).Run(ledgerRecovery));
            Assert.Equal(1, repaired.AddedParticipants);
            Assert.Equal(originalNode, File.ReadAllBytes(nodes[0]));
            Assert.Equal(2, FileVerifiedInstallationLedger.Read(root).Participants.Count);
            Assert.Equal(0, Ok(ReconcileStandaloneLedger.Get(new(next)).Run(ledgerRecovery)).AddedParticipants);
            Assert.Equal(attemptsBefore, Directory.GetFiles(attemptsRoot, "attempt-*.json").Length);
            Assert.Equal(originalManifestBytes, File.ReadAllBytes(oldManifest));
            Assert.Equal(2, confirmation.Count);
        }
        catch (Exception ex)
        {
            failure = ex;
            throw new InvalidOperationException("Synthetic IIS cross-Composition fixture failed. Last phase: " +
                LastJournalPhase(root), ex);
        }
        finally
        {
            try
            {
                foreach (var site in new[] { "a-new-service", "z-old-service" })
                {
                    RemoveDisposableIisObject("site", site, "site.name");
                    RemoveDisposableIisObject("apppool", site, "apppool.name");
                }
                DeleteFixtureTree(root);
                DeleteFixtureTree(sourceRoot);
            }
            catch (Exception) when (failure is not null) { }
        }
    }

    private sealed record DifferentialParticipant(string Name, string Repository,
        string ProjectPrefix, string Commit);

    private static PublisherToolchain PreparePortableNodeFixture(string root)
    {
        var source = Environment.GetEnvironmentVariable("APP_PUBLISHER_TEST_NODE_HOME")
            ?? throw new InvalidOperationException("Real IIS CI must supply the fixture Node distribution.");
        PublisherLocalConfiguration.Initialize(root);
        var folder = Path.Combine(root, ".publisher", "Tools");
        Directory.CreateDirectory(folder);
        foreach (var binary in new[] { "node.exe", "npm.cmd" })
            File.Copy(Path.Combine(source, binary), Path.Combine(folder, binary));
        var npm = Path.Combine(source, "node_modules", "npm");
        foreach (var file in Directory.EnumerateFiles(npm, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(folder, "node_modules", "npm", Path.GetRelativePath(npm, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
        File.WriteAllText(PublisherLocalConfiguration.ConfigPath(root), "node-path: '.publisher/Tools'\n");
        var config = PublisherLocalConfiguration.Read(root);
        var tools = PublisherToolchain.Resolve(root, config.GitPath, config.NodePath);
        Assert.Equal(folder, tools.NodeDirectory);
        return tools;
    }

    private static void CreateDifferentialParticipant(string path, string project, string? nodeDirectory = null)
    {
        Directory.CreateDirectory(path);
        Git(path, "init", "--quiet");
        Git(path, "config", "user.name", "Standalone CI");
        Git(path, "config", "user.email", "standalone@example.invalid");
        var frontendTarget = nodeDirectory is null ? "" : """
            <ItemGroup><Content Include="frontend-proof.txt" CopyToPublishDirectory="Always" /></ItemGroup>
            <Target Name="BuildPortableFrontend" BeforeTargets="BeforeBuild">
              <Exec WorkingDirectory="$(MSBuildProjectDirectory)" Command="node verify-node.cjs" />
              <Exec WorkingDirectory="$(MSBuildProjectDirectory)" Command="npm --offline --ignore-scripts=false run verify-portable" />
            </Target>
            """;
        File.WriteAllText(Path.Combine(path, project + ".Hosting.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
              {{frontendTarget}}
            </Project>
            """);
        if (nodeDirectory is not null)
        {
            File.WriteAllText(Path.Combine(path, "package.json"), """
                {"name":"publisher-fixture","version":"1.0.0","private":true,
                "scripts":{"verify-portable":"node verify-node.cjs npm"}}
                """);
            File.WriteAllText(Path.Combine(path, "verify-node.cjs"), $"""
                const path = require('node:path');
                const fs = require('node:fs');
                const expected = {{JsonSerializer.Serialize(nodeDirectory)}};
                const same = (a,b) => typeof a === 'string' && path.resolve(a).toLowerCase() === path.resolve(b).toLowerCase();
                if (!same(process.execPath, path.join(expected, 'node.exe'))) throw Error('Configured portable Node was not selected');
                if (process.argv[2] === 'npm') {
                  if (!same(process.env.npm_execpath, path.join(expected, 'node_modules', 'npm', 'bin', 'npm-cli.js'))) throw Error('Configured portable npm was not selected');
                  fs.writeFileSync('frontend-proof.txt', 'portable-node-and-npm');
                }
                """);
        }
        File.WriteAllText(Path.Combine(path, "Program.cs"), """
            var builder = WebApplication.CreateBuilder(args);
            var app = builder.Build();
            app.MapGet("/healthz", () => Results.Ok("ready"));
            app.Run();
            """);
        File.WriteAllText(Path.Combine(path, "appsettings.json"), "{}");
        Git(path, "add", "--all");
        Git(path, "commit", "--quiet", "-m", "Standalone differential synthetic participant");
        Git(path, "tag", "v0.1");
    }

    private static void CreateDifferentialComposition(string path,
        IReadOnlyList<DifferentialParticipant> participants)
    {
        Directory.CreateDirectory(Path.Combine(path, "AppHost"));
        Git(path, "init", "--quiet");
        Git(path, "config", "user.name", "Standalone CI");
        Git(path, "config", "user.email", "standalone@example.invalid");
        var modules = string.Join("", participants.Select(p =>
            "[submodule \"" + p.Name + "\"]\n\tpath = services/" + p.Name +
            "\n\turl = https://github.com/" + p.Repository + ".git\n"));
        File.WriteAllText(Path.Combine(path, ".gitmodules"), modules);
        File.WriteAllText(Path.Combine(path, "publication-tags.json"),
            JsonSerializer.Serialize(new { participants = participants.ToDictionary(
                p => "services/" + p.Name, _ => "v0.1") }));
        File.WriteAllText(Path.Combine(path, "publication-configuration.json"),
            JsonSerializer.Serialize(new { format = 2, applications = participants.Select(p =>
                new { resource = p.Name + "-hosting", settings = new { } }).ToArray() }));
        File.WriteAllText(Path.Combine(path, "AppHost", "AppHost.csproj"),
            "<Project Sdk=\"Aspire.AppHost.Sdk/13.6.5\"><ItemGroup>" +
            string.Join("", participants.Select(p => "<ProjectReference Include=\"../services/" + p.Name +
                "/" + p.ProjectPrefix + ".Hosting.csproj\" />")) +
            "</ItemGroup></Project>");
        File.WriteAllText(Path.Combine(path, "AppHost", "AppHost.cs"),
            "using Projects;\nvar builder = DistributedApplication.CreateBuilder(args);\n" +
            string.Join("", participants.Select(p =>
                "builder.AddProject<" + p.ProjectPrefix + "_Hosting>(\"" + p.Name +
                "-hosting\").WithHttpHealthCheck(\"/healthz\");\n")) +
            "builder.Build().Run();\n");
        Git(path, "add", "--all");
        foreach (var participant in participants)
            Git(path, "update-index", "--add", "--cacheinfo",
                "160000," + participant.Commit + ",services/" + participant.Name);
        Git(path, "commit", "--quiet", "-m", "Pinned Standalone multi-Composition synthetic fixture");
        Git(path, "tag", "v0.1");
    }
}
