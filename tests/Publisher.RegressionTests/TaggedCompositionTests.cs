using System.Diagnostics;
using System.Collections.Immutable;
using Publisher.Work.Preparation;
using Publisher.Work.Laboratory;
using Publisher.Work.Laboratory.Features;
using Publisher.Work.Preparation.Features;
using Publisher.Work.Profiles;
using Publisher.Work.Sources;
using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;

namespace Publisher.RegressionTests;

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
    [InlineData(false)]
    [InlineData(true)]
    public void Real_dotnet_preparation_requires_every_application_to_publish(bool failSecond)
    {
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
                    : """
                      var app = WebApplication.CreateBuilder(args).Build();
                      app.MapGet("/healthz", () => Results.Ok());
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
                Assert.True(File.Exists(Path.Combine(aDirectory, "A.Hosting.dll")));
                Assert.True(File.Exists(Path.Combine(bDirectory, "B.Hosting.dll")));
                foreach (var artifact in new[] { aDirectory, bDirectory })
                {
                    var config = File.ReadAllText(Path.Combine(artifact, "web.config"));
                    Assert.Contains("ASPNETCORE_ENVIRONMENT", config);
                    Assert.Contains("Staging", config);
                }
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
