using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Work.Sources;
using Publisher.Work.Standalone;
using Publisher.Work.Standalone.Features;
using Xunit;

namespace Publisher.StandaloneTests;

// The only real-IIS test in this project. Runs exclusively on a disposable,
// elevated Windows GitHub Actions runner with the host fixture enabled.
public sealed partial class StandaloneWindowsIisTests
{
    private static T Ok<T>(Fin<T> result) =>
        result.Match(Succ: x => x, Fail: e => throw new InvalidOperationException(e.ToString()));

    [Fact]
    public void Install_versioned_local_git_fixture_on_real_iis_and_reject_overwrite()
    {
        if (Environment.GetEnvironmentVariable("APP_PUBLISHER_TEST_IIS_EXECUTION") != "true") return;
        Assert.True(OperatingSystem.IsWindows());
        Assert.Equal("true", Environment.GetEnvironmentVariable("GITHUB_ACTIONS"));
        Assert.Equal("Windows", Environment.GetEnvironmentVariable("RUNNER_OS"));

        var suffix = Guid.NewGuid().ToString("N")[..10];
        var owner = "ci" + suffix;
        var participantName = "standalone-" + suffix;
        var compositionRepository = owner + "/composition";
        var participantRepository = owner + "/" + participantName;
        var sourceRoot = Path.Combine(Path.GetTempPath(), "publisher-standalone-source-" + suffix);
        var compositionPath = Path.Combine(sourceRoot, "composition");
        var participantPath = Path.Combine(sourceRoot, "participant");
        var root = Path.Combine(Environment.GetEnvironmentVariable("SystemDrive") + @"\",
            "inetpub", "publisher-standalone-" + suffix);
        var siteName = participantName;
        var port = Random.Shared.Next(48100, 58900);
        var repositories = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [compositionRepository] = compositionPath,
            [participantRepository] = participantPath
        };
        Exception? testFailure = null;
        string? syntheticIisDetail = null;
        try
        {
            Directory.CreateDirectory(sourceRoot);
            Directory.CreateDirectory(root);
            CreateParticipant(participantPath);
            var participantCommit = Git(participantPath, "rev-parse", "HEAD").Trim();
            CreateComposition(compositionPath, participantRepository, participantCommit);
            var composition = Ok(RepositoryReference.Transform(new(compositionRepository)));
            var tag = Ok(PublicationTag.Transform(new("v0.1")));
            var version = Ok(ResolvedPublicationTag.Transform(new(composition, tag,
                GitTagReader.ReadLocalRepository(compositionPath))));
            var source = TaggedCompositionInspector.InspectFixture(version, repositories);
            var verified = Ok(VersionedComposition.Transform(new(version, source)));
            var plan = Ok(StandaloneInstallationPlan.Transform(new(verified,
                DeploymentEnvironment.Staging, Ok(WindowsInstallDirectory.Transform(new(root))),
                Ok(LaboratoryPort.Transform(new(port))))));
            var target = Assert.Single(plan.Targets);
            Assert.Equal(siteName, target.SiteName);

            var inspection = new InspectStandaloneInstallation.Request(composition, tag,
                DeploymentEnvironment.Staging, plan.Root, plan.FirstPort);
            var sourceAlgebra = new SourceDiscoveryAlgebra(
                _ => IO.lift(() => GitTagReader.ReadLocalRepository(compositionPath)),
                v => IO.lift(() => TaggedCompositionInspector.InspectFixture(v, repositories)));
            var inspector = new StandaloneIisInspector();
            var observation = new StandaloneInspectionAlgebra(sourceAlgebra, inspector.Observe);
            var ownerConfirmations = 0;
            var installer = new StandaloneIisInstaller(false, settings =>
            {
                ownerConfirmations++;
                Assert.Equal(1, settings.Count);
                Assert.True(File.Exists(settings[0]));
                // Synthetic settings only. Production values remain owner-managed
                // and never enter Publisher logs or journals.
                File.WriteAllText(settings[0], "{}");
                return true;
            }, () => PreparationWorkspaceRegistry.ForFixture(repositories),
                detail => syntheticIisDetail = detail);
            var execution = new StandaloneExecutionAlgebra(observation, installer.Install);
            var action = ExecuteStandaloneInstallation.Get(new(inspection));

            // A directory with no matching IIS site must never be adopted,
            // deleted or overwritten, even if its name matches a source repo.
            Directory.CreateDirectory(target.Destination.Value);
            var foreign = Path.Combine(target.Destination.Value, "foreign.txt");
            File.WriteAllText(foreign, "preserve");
            Assert.True(action.Run(execution).IsFail);
            Assert.Equal("preserve", File.ReadAllText(foreign));
            Assert.Equal(0, ownerConfirmations);
            Assert.False(Directory.Exists(Path.Combine(root, ".publisher")));
            Directory.Delete(target.Destination.Value, recursive: true);

            var before = inspector.Observe(plan).Run();
            Assert.True(before.IisAvailable);
            Assert.True(before.IsElevated);
            Assert.True(before.AspNetCoreModuleAvailable);
            Assert.True(before.DotnetSdkAvailable);
            Assert.True(before.HostingRuntimeAvailable);
            Assert.True(Ok(StandaloneCoincidence.Transform(new(plan, before))).AllCreation);

            var outcome = action.Run(execution);
            var completed = Ok(outcome);
            Assert.NotEqual(Guid.Empty, completed.AttemptId);
            Assert.Equal(1, ownerConfirmations);
            var installed = inspector.Observe(plan).Run();
            var existing = Ok(StandaloneCoincidence.Transform(new(plan, installed)));
            Assert.Equal(StandaloneCoincidenceKind.ExistingInstallationCandidate,
                Assert.Single(existing.Items).Kind);
            // ACLs are written by the embedded Windows PowerShell 5.1
            // provisioner, not by the xUnit process or its PowerShell host.
            // Check persisted explicit permissions for the dedicated pool.
            var assignedSid = new NTAccount("IIS AppPool\\" + siteName)
                .Translate(typeof(SecurityIdentifier));
            var installedAcl = new DirectoryInfo(target.Destination.Value)
                .GetAccessControl(AccessControlSections.Access);
            var explicitRules = installedAcl.GetAccessRules(
                includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>();
            Assert.Contains(explicitRules, rule =>
                rule.IdentityReference.Equals(assignedSid) &&
                rule.AccessControlType == AccessControlType.Allow &&
                (rule.FileSystemRights & FileSystemRights.ReadAndExecute) ==
                    FileSystemRights.ReadAndExecute &&
                rule.InheritanceFlags.HasFlag(InheritanceFlags.ContainerInherit) &&
                rule.InheritanceFlags.HasFlag(InheritanceFlags.ObjectInherit));

            var installedTarget = Assert.Single(installed.Targets);
            Assert.True(installedTarget.SiteAutoStart);
            Assert.True(installedTarget.PoolAutoStart);
            Assert.True(installedTarget.SiteStarted);
            Assert.True(installedTarget.PoolStarted);
            Assert.True(installedTarget.PoolConfigurationMatches);
            var provenance = installedTarget.InstalledVersion;
            Assert.NotNull(provenance);
            Assert.Equal(participantCommit, provenance.Commit);
            Assert.Equal(participantRepository, provenance.Repository);
            Assert.Equal("v0.1", provenance.Version);
            Assert.Equal(compositionRepository, provenance.Composition);
            Assert.Equal("v0.1", provenance.CompositionTag);
            Assert.True(provenance.InstallationVerified);
            var journal = Path.Combine(root, ".publisher", "attempts",
                "attempt-" + completed.AttemptId.ToString("N") + ".json");
            Assert.True(File.Exists(journal));
            using (var data = JsonDocument.Parse(File.ReadAllText(journal)))
            {
                var events = data.RootElement.GetProperty("events");
                Assert.Equal("Succeeded", events[events.GetArrayLength() - 1].GetProperty("phase").GetString());
            }

            // No subsequent apply may treat an existing site as a fresh target.
            Assert.True(action.Run(execution).IsFail);
            Assert.Equal(1, ownerConfirmations);
            Assert.True(File.Exists(journal));

            // Independently verify admission: an orphaned snapshot or a
            // second nonterminal attempt must stop all subsequent installs.
            var attemptsRoot = Path.GetDirectoryName(journal)!;
            var orphan = Path.Combine(attemptsRoot, ".interrupted.tmp");
            File.WriteAllText(orphan, "interrupted");
            try { Assert.Throws<IOException>(() => StandalonePublicationJournal.Open(plan)); }
            finally { File.Delete(orphan); }
            var unresolved = Path.Combine(attemptsRoot, "attempt-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(unresolved, "{\"schemaVersion\":1,\"events\":[{\"phase\":\"ProvisioningStarted\"}]}");
            try
            {
                var failure = Assert.Throws<PublisherOperatorException>(() => StandalonePublicationJournal.Open(plan));
                Assert.Equal("APP04", failure.Code);
            }
            finally { File.Delete(unresolved); }
            Assert.True(File.Exists(journal));
        }
        catch (Exception failure)
        {
            testFailure = failure;
            // No application configuration values enter test diagnostics;
            // only our own durable journal event labels are inspected.
            throw new InvalidOperationException(
                "Synthetic Standalone IIS fixture failed; last journal phase: " +
                LastJournalPhase(root) +
                (string.IsNullOrWhiteSpace(syntheticIisDetail) ? "" :
                    "; fixture-only IIS diagnostic: " + syntheticIisDetail),
                failure);
        }
        finally
        {
            // Cleanup cannot conceal a failed assertion or installation.
            // Every path below is freshly derived from this CI-only nonce.
            try
            {
                RemoveDisposableIisObject("site", siteName, "site.name");
                RemoveDisposableIisObject("apppool", siteName, "apppool.name");
                DeleteFixtureTree(root);
                DeleteFixtureTree(sourceRoot);
            }
            catch (Exception) when (testFailure is not null)
            {
                // Preserve the original exception and its journal phase.
            }
        }
    }

    private static string LastJournalPhase(string root)
    {
        try
        {
            var path = Path.Combine(root, ".publisher", "attempts");
            if (!Directory.Exists(path)) return "not opened";
            var attempts = Directory.EnumerateFiles(path, "attempt-*.json").ToArray();
            if (attempts.Length != 1) return "attempt count " + attempts.Length;
            using var json = JsonDocument.Parse(File.ReadAllText(attempts[0]));
            var events = json.RootElement.GetProperty("events");
            var phases = events.EnumerateArray()
                .Select(e => e.GetProperty("phase").GetString() ?? "unknown")
                .TakeLast(8).ToArray();
            return phases.Length == 0 ? "empty journal" : string.Join(" > ", phases);
        }
        catch { return "unreadable journal"; }
    }

    private static void DeleteFixtureTree(string path)
    {
        if (!Directory.Exists(path)) return;
        // Git stores object files read-only on Windows; they must be made
        // writable before deleting only this test-owned directory tree.
        foreach (var entry in Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked disposable test tree cannot be deleted safely.");
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(entry, attributes & ~FileAttributes.ReadOnly);
        }
        Directory.Delete(path, recursive: true);
    }

    private static void CreateParticipant(string path)
    {
        Directory.CreateDirectory(path);
        Git(path, "init", "--quiet");
        Git(path, "config", "user.name", "Standalone CI");
        Git(path, "config", "user.email", "standalone@example.invalid");
        File.WriteAllText(Path.Combine(path, "Demo.Hosting.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(path, "Program.cs"), """
            var builder = WebApplication.CreateBuilder(args);
            var app = builder.Build();
            app.MapGet("/healthz", () => Results.Ok("ready"));
            app.Run();
            """);
        File.WriteAllText(Path.Combine(path, "appsettings.json"), "{}");
        Git(path, "add", "--all");
        Git(path, "commit", "--quiet", "-m", "Synthetic standalone Hosting fixture");
        Git(path, "tag", "v0.1");
    }

    private static void CreateComposition(string path, string participantRepository, string participantCommit)
    {
        Directory.CreateDirectory(path);
        Directory.CreateDirectory(Path.Combine(path, "AppHost"));
        Git(path, "init", "--quiet");
        Git(path, "config", "user.name", "Standalone CI");
        Git(path, "config", "user.email", "standalone@example.invalid");
        File.WriteAllText(Path.Combine(path, ".gitmodules"),
            "[submodule \"demo\"]\n\tpath = services/demo\n\turl = https://github.com/" + participantRepository + ".git\n");
        File.WriteAllText(Path.Combine(path, "publication-tags.json"),
            "{\"participants\":{\"services/demo\":\"v0.1\"}}\n");
        File.WriteAllText(Path.Combine(path, "publication-configuration.json"),
            "{\"format\":2,\"applications\":[{\"resource\":\"demo-hosting\",\"settings\":{}}]}\n");
        File.WriteAllText(Path.Combine(path, "AppHost", "AppHost.csproj"), """
            <Project Sdk="Aspire.AppHost.Sdk/13.6.5">
              <ItemGroup>
                <ProjectReference Include="../services/demo/Demo.Hosting.csproj" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(path, "AppHost", "AppHost.cs"), """
            using Projects;
            var builder = DistributedApplication.CreateBuilder(args);
            builder.AddProject<Demo_Hosting>("demo-hosting").WithHttpHealthCheck("/healthz");
            builder.Build().Run();
            """);
        Git(path, "add", "--all");
        Git(path, "update-index", "--add", "--cacheinfo", "160000," + participantCommit + ",services/demo");
        Git(path, "commit", "--quiet", "-m", "Synthetic pinned standalone Composition");
        Git(path, "tag", "v0.1");
    }

    private static string Git(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Synthetic Git fixture could not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000) || process.ExitCode != 0)
            throw new IOException("Synthetic Git fixture failed at " + arguments[0] + ".");
        _ = error.GetAwaiter().GetResult();
        return output.GetAwaiter().GetResult();
    }

    private static void RemoveDisposableIisObject(string type, string name, string property)
    {
        if (!OperatingSystem.IsWindows()) return;
        var appcmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "inetsrv", "appcmd.exe");
        if (!File.Exists(appcmd)) return;
        // Deletion is restricted by this test to fresh, GUID-derived CI names.
        RunAppCmd(appcmd, "stop", type, "/" + property + ":" + name);
        RunAppCmd(appcmd, "delete", type, name);
    }

    private static void RunAppCmd(string executable, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start);
        if (process is null) return;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000)) process.Kill(entireProcessTree: true);
        _ = stdout.GetAwaiter().GetResult();
        _ = stderr.GetAwaiter().GetResult();
        // Cleanup is best effort: test assertions are the authoritative result.
    }
}
