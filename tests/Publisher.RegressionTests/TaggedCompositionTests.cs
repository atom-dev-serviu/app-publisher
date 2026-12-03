using System.Diagnostics;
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
