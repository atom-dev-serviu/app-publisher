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
            Git(service, "tag", "v0.1");
            File.WriteAllText(Path.Combine(service, "new.txt"), "newer version");
            Commit(service, "newer");
            Git(service, "tag", "v0.2");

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
            File.WriteAllText(manifest, """{"participants":{"services/service":"v0.1"}}""");
            Commit(root, "valid");
            Git(root, "tag", "-a", "v0.1", "-m", "composition");
            var map = new Dictionary<string, string> { ["example/composition"] = root, ["example/service"] = service, ["example/shared"] = shared };
            var version = Resolve(root, "v0.1");
            var observation = TaggedCompositionInspector.InspectFixture(version, map);
            var accepted = Success(VersionedComposition.Transform(new(version, observation)));
            Assert.Equal(serviceCommit, Assert.Single(accepted.Participants).Source.Commit.Value);
            Assert.Equal("v0.1", Assert.Single(accepted.Participants).Tag.Value);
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

            File.WriteAllText(manifest, """{"participants":{"services/service":"v0.2"}}""");
            Commit(root, "mismatch");
            Git(root, "tag", "v0.2");
            var mismatchedVersion = Resolve(root, "v0.2");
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
            var service = CreateRepo(fixture.FullName, "service");
            foreach (var name in new[] { "A", "B" })
            {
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
                      app.MapGet("/healthz", () => app.Configuration["Example:Shared"] == "synthetic-configured-value"
                          && app.Configuration["Example:Enabled"] == "true" ? Results.Ok() : Results.StatusCode(503));
                      app.Run();
                      """);
            }
            var serviceCommit = Commit(service, "apps");
            Git(service, "tag", "v0.1");

            var root = CreateRepo(fixture.FullName, "composition");
            Directory.CreateDirectory(Path.Combine(root, "AppHost"));
            File.WriteAllText(Path.Combine(root, "AppHost", "AppHost.csproj"), """
                <Project Sdk="Aspire.AppHost.Sdk/13.6.5"><ItemGroup>
                  <ProjectReference Include="../services/service/A/A.Hosting.csproj" />
                  <ProjectReference Include="../services/service/B/B.Hosting.csproj" />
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
            AddLink(root, "services/service", "example/service", serviceCommit);
            File.WriteAllText(Path.Combine(root, "publication-tags.json"), """{"participants":{"services/service":"v0.1"}}""");
            File.WriteAllText(Path.Combine(root, "publication-configuration.json"), """
                {
                  "format":1,
                  "applications":[
                    {"resource":"app-a","required":["Example__Shared"],"publicValues":[{"variable":"Example__Enabled","value":"true"}],"endpoints":[],"sqlConnections":[]},
                    {"resource":"app-b","required":["Example__Shared"],"publicValues":[{"variable":"Example__Enabled","value":"true"}],"endpoints":[{"variable":"Example__ServiceUrl","target":"app-a"}],"sqlConnections":[]}
                  ],
                  "sharedValues":[{"members":[{"resource":"app-a","variable":"Example__Shared"},{"resource":"app-b","variable":"Example__Shared"}]}]
                }
                """);
            Commit(root, "composition");
            Git(root, "tag", "v0.1");

            registry = PreparationWorkspaceRegistry.ForFixture(new Dictionary<string, string>
            {
                ["example/composition"] = root, ["example/service"] = service
            });
            var builder = new DotnetArtifactBuilder(registry);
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
                }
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
        var lab = Success(LaboratoryProfilePlan.Transform(new(profile, prepared.Workspace.Composition, root,
            Success(LaboratoryPort.Transform(new(42280))))));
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
            var config = new IisOperationalConfigurationInspector(registry);
            Assert.True(CheckOperationalConfiguration.Get(new(stage)).Run(config.CreateAlgebra()).IsFail);
            foreach (var target in plan.Applications)
            {
                // Fixture-only public test values; no actual credentials in argv.
                Query("set", "config", "-section:system.applicationHost/applicationPools",
                    "/+[name='" + target.Pool.Value + "'].environmentVariables.[name='Example__Shared',value='synthetic-configured-value']", "/commit:apphost");
                Query("set", "config", "-section:system.applicationHost/applicationPools",
                    "/+[name='" + target.Pool.Value + "'].environmentVariables.[name='Example__Enabled',value='true']", "/commit:apphost");
            }
            var b = plan.Applications.Single(a => a.Application.Resource.Value == "app-b");
            var a = plan.Applications.Single(a => a.Application.Resource.Value == "app-a");
            Query("set", "config", "-section:system.applicationHost/applicationPools",
                "/+[name='" + b.Pool.Value + "'].environmentVariables.[name='Example__ServiceUrl',value='" + a.Binding.Address.Value + "']", "/commit:apphost");
            var checkedConfig = Success(CheckOperationalConfiguration.Get(new(stage)).Run(config.CreateAlgebra())).Configuration;
            Query("set", "config", "-section:system.applicationHost/applicationPools",
                "/+[name='" + b.Pool.Value + "'].environmentVariables.[name='Example__Undeclared',value='fixture']", "/commit:apphost");
            Assert.True(CheckOperationalConfiguration.Get(new(stage)).Run(config.CreateAlgebra()).IsFail);
            Query("set", "config", "-section:system.applicationHost/applicationPools",
                "/-[name='" + b.Pool.Value + "'].environmentVariables.[name='Example__Undeclared']", "/commit:apphost");
            Assert.Equal(stage, checkedConfig.Stage);
            Assert.DoesNotContain("synthetic-configured-value", checkedConfig.ToString());
            // A source artifact cannot silently override the selected provider.
            var artifact = stage.Preparation.Applications.First();
            var webConfig = Path.Combine(artifact.Directory.Value, "web.config");
            var originalBytes = File.ReadAllBytes(webConfig);
            var originalConfig = File.ReadAllText(webConfig);
            File.WriteAllText(webConfig, originalConfig.Replace("</environmentVariables>",
                "<environmentVariable name=\"Example__Shared\" value=\"changed\" /></environmentVariables>"));
            Assert.False(IisOperationalConfigurationInspector.NoArtifactOverrides(artifact));
            Assert.True(CheckOperationalConfiguration.Get(new(stage)).Run(config.CreateAlgebra()).IsFail);
            File.WriteAllBytes(webConfig, originalBytes);
            // Restore exact bytes; generated XML may have an encoding BOM.
            Assert.True(IisOperationalConfigurationInspector.NoArtifactOverrides(artifact));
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
            var baseRuntime = new LoopbackIisInstallation(registry, cancel.Token).CreateAlgebra(cancelJournal);
            var cancelling = new Publisher.Work.Publications.InstallationExecutionAlgebra(cancelJournal,
                staged => IO.lift(() =>
                {
                    Success(CheckOperationalConfiguration.Get(new(staged)).Run(new IisOperationalConfigurationInspector(registry).CreateAlgebra()));
                    return baseRuntime.Revalidate(staged).Run();
                }), (target, artifact) => baseRuntime.Copy(target, artifact).Map(u =>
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
            var grounded = new LoopbackIisInstallation(registry, healthTimeout: unhealthy ? TimeSpan.FromSeconds(30) : null)
                .CreateAlgebra(trackedJournal);
            var runtime = new Publisher.Work.Publications.InstallationExecutionAlgebra(trackedJournal,
                staged => IO.lift(() =>
                {
                    Success(CheckOperationalConfiguration.Get(new(staged)).Run(new IisOperationalConfigurationInspector(registry).CreateAlgebra()));
                    return grounded.Revalidate(staged).Run();
                }), grounded.Copy, grounded.Start, grounded.VerifyHealth, grounded.RecoverBeforeStartup,
                grounded.CleanupWorkspace, grounded.CancellationRequested);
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
