using System.Collections.Immutable;
using System.Diagnostics;
using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Planning;
using Publisher.Work.Preparation;
using Publisher.Work.Preparation.Features;
using Publisher.Work.Profiles;
using Publisher.Work.Profiles.Features;
using Publisher.Work.Publications.Features;
using Publisher.Work.Sources;

namespace Publisher.RegressionTests;

public sealed partial class DifferentialPlanningTests
{
    [Fact]
    public void Actual_dotnet_artifact_preparation_publishes_only_the_new_product_from_pinned_checkout()
    {
        var root = Directory.CreateTempSubdirectory("publisher-differential-git-");
        PreparationWorkspaceRegistry? registry = null;
        try
        {
            var owners = Shared.Append(Management).ToArray();
            var repositoryPaths = new Dictionary<string, string>();
            var revisions = new Dictionary<string, string>();
            foreach (var owner in owners)
            {
                var local = CreateFixtureRepository(root.FullName, owner.Resource);
                repositoryPaths[owner.Repository] = local;
                var projectPath = Path.Combine(local, owner.Project.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(projectPath)!);
                File.WriteAllText(projectPath, """
                    <Project Sdk="Microsoft.NET.Sdk.Web">
                      <PropertyGroup>
                        <TargetFramework>net10.0</TargetFramework>
                        <ImplicitUsings>enable</ImplicitUsings>
                      </PropertyGroup>
                    </Project>
                    """);
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(projectPath)!, "Program.cs"), """
                    var app = WebApplication.CreateBuilder(args).Build();
                    app.MapGet("/healthz", () => Results.Ok());
                    app.Run();
                    """);
                revisions[owner.Path] = CommitFixture(local, "owner Hosting source");
                GitFixture(local, "tag", "v0.1");
            }

            var landingRoot = CreateFixtureComposition(root.FullName, "landing-composition",
                "atom-dev-serviu/landing-composition", Shared, repositoryPaths, revisions);
            var managementRoot = CreateFixtureComposition(root.FullName, "management-composition",
                "atom-dev-serviu/account-management-composition", owners, repositoryPaths, revisions);
            var map = new Dictionary<string, string>(repositoryPaths)
            {
                ["atom-dev-serviu/landing-composition"] = landingRoot,
                ["atom-dev-serviu/account-management-composition"] = managementRoot
            };
            VersionedComposition ReadComposition(string directory, string repo)
            {
                var version = Require(ResolvedPublicationTag.Transform(new(
                    Require(RepositoryReference.Transform(new(repo))),
                    Require(PublicationTag.Transform(new("v0.1"))),
                    GitTagReader.ReadLocalRepository(directory))));
                var observation = TaggedCompositionInspector.InspectFixture(version, map);
                return Require(VersionedComposition.Transform(new(version, observation)));
            }

            var landing = ReadComposition(landingRoot, "atom-dev-serviu/landing-composition");
            var management = ReadComposition(managementRoot, "atom-dev-serviu/account-management-composition");
            var before = Bindings(landing, "differential-landing");
            var after = Bindings(management, "differential-management");
            var prior = SuccessfulLanding(landing, before);
            var expected = Evaluate(management, after, [prior], Observed(prior), Iis(after));
            Assert.Equal(4, expected.Decisions.Count(x => x.Operation == DifferentialOperationKind.Conserve));
            Assert.Equal(1, expected.Decisions.Count(x => x.Operation == DifferentialOperationKind.Install));

            var name = after.Profile;
            var profile = Require(Profile.Transform(new(name, management.Version.Repository,
                [DeploymentEnvironment.Staging])));
            var profiles = new ProfileAlgebra(_ => IO.lift(() => false),
                _ => IO.lift(() => LanguageExt.Prelude.Some(profile)),
                () => IO.lift(() => ImmutableArray.Create(profile)));
            var sources = new SourceAlgebra(profiles,
                _ => IO.lift(() => GitTagReader.ReadLocalRepository(managementRoot)));
            var inspected = new SourceInspectionAlgebra(sources,
                version => IO.lift(() => TaggedCompositionInspector.InspectFixture(version, map)));
            var planning = new DifferentialPlanningAlgebra(inspected,
                new FixtureDifferentialBindings(profile, after),
                new FixtureDifferentialHistory([prior]),
                _ => IO.lift(() => Iis(after)),
                (_, _, _) => IO.lift(() => Observed(prior)));

            registry = PreparationWorkspaceRegistry.ForFixture(map);
            var builder = new DotnetArtifactBuilder(registry, generateEnvironmentTemplate: true);
            var preparing = new PreparationAlgebra(sources,
                registry.Acquire, builder.Restore, builder.Build, builder.Publish);
            var runtime = new DifferentialStagingAlgebra(planning, preparing, builder.ObserveArtifacts);
            var result = StageDifferentialPreparation.Get(new(name, management.Version.Tag,
                DeploymentEnvironment.Staging)).Run(runtime);
            Assert.True(result.IsSucc, result.Match(
                Succ: _ => "Staged", Fail: e => e.ToString()));
            var stage = Require(result).Stage.Match(
                Some: x => x, None: () => throw new InvalidOperationException("Expected prepared artifacts."));
            Assert.Equal(expected, stage.Candidate);
            Assert.Equal(4, stage.Preparation.Scope.Conserved.Count());
            var artifact = Assert.Single(stage.Preparation.Applications);
            Assert.Equal(Management.Resource, artifact.Application.Resource.Value);
            Assert.True(File.Exists(Path.Combine(artifact.Directory.Value, "web.config")));
            Assert.True(File.Exists(Path.Combine(artifact.Directory.Value, "appsettings.Staging.json")));
            Assert.Contains(artifact.Manifest.Files, f => f.RelativePath.EndsWith(".runtimeconfig.json"));
            var artifactRoot = Path.Combine(stage.Preparation.Workspace.Directory.Value, "artifacts");
            Assert.Equal(new[] { Management.Resource },
                Directory.GetDirectories(artifactRoot).Select(Path.GetFileName).ToArray());
            Assert.True(Directory.Exists(stage.Preparation.Workspace.Directory.Value));
        }
        finally
        {
            registry?.DeleteOwnedWorkspaces();
            foreach (var file in root.EnumerateFiles("*", SearchOption.AllDirectories))
                file.Attributes &= ~FileAttributes.ReadOnly;
            root.Delete(recursive: true);
        }
    }

    private static string CreateFixtureComposition(string parent, string name, string repository,
        Owner[] owners, IReadOnlyDictionary<string, string> repositories, IReadOnlyDictionary<string, string> revisions)
    {
        var directory = CreateFixtureRepository(parent, name);
        var appHost = Directory.CreateDirectory(Path.Combine(directory, "AppHost")).FullName;
        var references = string.Join(Environment.NewLine, owners.Select(o =>
            $"<ProjectReference Include=\"../{o.Path}/{o.Project}\" />"));
        File.WriteAllText(Path.Combine(appHost, "AppHost.csproj"),
            "<Project Sdk=\"Aspire.AppHost.Sdk/13.6.5\"><ItemGroup>" + references + "</ItemGroup></Project>");

        string ProjectType(Owner owner) => Path.GetFileNameWithoutExtension(owner.Project).Replace('.', '_');
        string Variable(Owner owner) => owner.Resource.Replace("-hosting", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        var statements = owners.Select(o =>
        {
            var waits = string.Concat(o.Waits.Select(w =>
                ".WaitFor(" + w.Replace("-hosting", "", StringComparison.Ordinal)
                    .Replace("-", "", StringComparison.Ordinal) + ")"));
            return $"var {Variable(o)} = builder.AddProject<{ProjectType(o)}>(\"{o.Resource}\"){waits}.WithHttpHealthCheck(\"{o.Health}\");";
        });
        File.WriteAllText(Path.Combine(appHost, "AppHost.cs"),
            "using Projects;\nvar builder = DistributedApplication.CreateBuilder(args);\n" +
            string.Join("\n", statements) + "\nbuilder.Build().Run();\n");

        File.WriteAllText(Path.Combine(directory, "publication-tags.json"),
            "{\"participants\":{" + string.Join(",", owners.Select(o =>
                $"\"{o.Path}\":\"v0.1\"")) + "}}");
        File.WriteAllText(Path.Combine(directory, "publication-configuration.json"),
            "{\"format\":2,\"applications\":[" + string.Join(",", owners.Select(o =>
                "{\"resource\":\"" + o.Resource + "\",\"settings\":{\"Example\":{\"Shared\":null}}}")) + "]}");
        File.WriteAllText(Path.Combine(directory, "NuGet.Config"), """
            <configuration><packageSources><clear/>
            <add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources></configuration>
            """);
        foreach (var owner in owners)
            AddFixtureLink(directory, owner.Path, owner.Repository, revisions[owner.Path]);
        CommitFixture(directory, "Composition");
        GitFixture(directory, "tag", "v0.1");
        return directory;
    }

    private static string CreateFixtureRepository(string parent, string name)
    {
        var directory = Directory.CreateDirectory(Path.Combine(parent, name)).FullName;
        GitFixture(directory, "init", "--quiet");
        GitFixture(directory, "config", "user.name", "Publisher Fixture");
        GitFixture(directory, "config", "user.email", "publisher-fixture@example.invalid");
        return directory;
    }

    private static void AddFixtureLink(string directory, string path, string repository, string sha)
    {
        File.AppendAllText(Path.Combine(directory, ".gitmodules"),
            $"[submodule \"{path}\"]\n path = {path}\n url = https://github.com/{repository}.git\n");
        GitFixture(directory, "update-index", "--add", "--cacheinfo", "160000," + sha + "," + path);
    }

    private static string CommitFixture(string directory, string message)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
            GitFixture(directory, "add", "--", Path.GetFileName(file));
        foreach (var child in Directory.EnumerateDirectories(directory)
            .Where(d => Path.GetFileName(d) != ".git"))
            GitFixture(directory, "add", "--", Path.GetFileName(child));
        GitFixture(directory, "commit", "--quiet", "-m", message);
        return GitFixture(directory, "rev-parse", "HEAD").Trim();
    }

    private static string GitFixture(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Fixture Git unavailable.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(30_000));
        Assert.True(process.ExitCode == 0, error.GetAwaiter().GetResult());
        return output.GetAwaiter().GetResult();
    }

    private sealed class FixtureDifferentialBindings(Profile profile, DeploymentBindingSet bindings)
        : ListBindings.Algebra
    {
        public IO<Option<Profile>> Find(ProfileName name) => IO.lift(() =>
            name == profile.Name ? LanguageExt.Prelude.Some(profile) : Option<Profile>.None);
        public IO<ImmutableArray<DeploymentBinding>> List(ProfileName name, DeploymentEnvironment env) =>
            IO.lift(() => bindings.Bindings.ToImmutableArray());
    }

    private sealed class FixtureDifferentialHistory(ImmutableArray<PublicationAttempt> attempts)
        : ListPublicationAttempts.Algebra
    {
        public IO<ImmutableArray<PublicationAttempt>> List() => IO.lift(() => attempts);
    }
}
