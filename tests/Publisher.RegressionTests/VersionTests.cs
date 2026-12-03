using System.Collections.Immutable;
using System.Diagnostics;
using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Profiles;
using Publisher.Work.Sources;
using Publisher.Work.Sources.Features;

namespace Publisher.RegressionTests;

public sealed class VersionTests
{
    private static readonly string A = new('a', 40);
    private static readonly string B = new('b', 40);
    private static T Success<T>(Fin<T> result) => result.Match(Succ: v => v, Fail: e => throw new InvalidOperationException(e.ToString()));
    private static RepositoryReference Repository => Success(RepositoryReference.Transform(new("example/landing")));
    private static PublicationTag Tag(string tag) => Success(PublicationTag.Transform(new(tag)));

    [Theory]
    [InlineData("v01.0")]
    [InlineData("v0.1-preview.1")]
    [InlineData("latest")]
    public void Rejects_unsupported_tag_syntax(string tag) =>
        Assert.True(PublicationTag.Transform(new(tag)).Match(Succ: _ => false, Fail: _ => true));

    [Fact]
    public void Latest_is_numeric_and_annotated_tags_resolve_to_peeled_object()
    {
        ImmutableArray<RemoteTagObservation> observed = [new("v0.2", A, null), new("v0.10", A, B), new("v1.0-preview.1", B, null)];
        var accepted = Success(ResolvedPublicationTag.Transform(new(Repository, Tag("v0.10"), observed)));
        Assert.Equal(A, accepted.TagObject.Value);
        Assert.Equal(B, accepted.TargetObject.Value);
        Assert.True(ResolvedPublicationTag.Transform(new(Repository, Tag("v0.2"), observed)).Match(Succ: _ => false, Fail: e => e.ToString().Contains("outdated")));
        Assert.True(ResolvedPublicationTag.Transform(new(Repository, Tag("v0.3"), observed)).Match(Succ: _ => false, Fail: _ => true));
    }

    [Fact]
    public void Rejects_ambiguous_aliases_and_contradictory_observations()
    {
        Assert.True(ResolvedPublicationTag.Transform(new(Repository, Tag("v1.0"),
            [new("v1.0", A, null), new("v1.0.0", B, null)])).Match(Succ: _ => false, Fail: _ => true));
        Assert.True(ResolvedPublicationTag.Transform(new(Repository, Tag("v1.0"),
            [new("v1.0", A, null), new("v1.0", B, null)])).Match(Succ: _ => false, Fail: _ => true));
        Assert.True(ResolvedPublicationTag.Transform(new(Repository, Tag("v1.0"),
            [new("v1.0", "invalid", null)])).Match(Succ: _ => false, Fail: _ => true));
    }

    [Fact]
    public void Missing_profile_never_contacts_remote()
    {
        var profiles = new ProfileAlgebra(_ => IO.lift(() => false), _ => IO.lift(() => Option<Profile>.None),
            () => IO.lift(() => ImmutableArray<Profile>.Empty));
        int calls = 0;
        var runtime = new SourceAlgebra(profiles, _ => IO.lift(() => { calls++; return ImmutableArray<RemoteTagObservation>.Empty; }));
        var name = Success(ProfileName.Transform(new("missing")));
        Assert.True(ResolvePublicationTag.Get(new(name, Tag("v0.1"))).Run(runtime).Match(Succ: _ => false, Fail: _ => true));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Real_git_fixture_resolves_lightweight_and_annotated_tags()
    {
        var folder = Directory.CreateTempSubdirectory("publisher-git-fixture-");
        try
        {
            Git(folder.FullName, "init");
            Git(folder.FullName, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid", "commit", "--allow-empty", "-m", "fixture");
            Git(folder.FullName, "tag", "v0.1");
            Git(folder.FullName, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid", "tag", "-a", "v0.2", "-m", "annotated");
            var tags = GitTagReader.ReadLocalRepository(folder.FullName);
            Assert.Equal(2, tags.Length);
            var first = Assert.Single(tags, x => x.Name == "v0.1");
            var second = Assert.Single(tags, x => x.Name == "v0.2");
            Assert.Null(first.PeeledObjectId);
            Assert.Equal(first.ObjectId, second.PeeledObjectId);
            Assert.NotEqual(second.ObjectId, second.PeeledObjectId);
            Assert.Equal(first.ObjectId, Success(ResolvedPublicationTag.Transform(new(Repository, Tag("v0.2"), tags))).TargetObject.Value);
        }
        finally
        {
            // Git stores read-only object files on Windows. This is exclusively
            // our test-created directory, not an installation or user checkout.
            foreach (var file in folder.EnumerateFiles("*", SearchOption.AllDirectories))
                file.Attributes &= ~FileAttributes.ReadOnly;
            folder.Delete(recursive: true);
        }
    }

    private static void Git(string dir, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = dir, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(30_000));
        Assert.True(process.ExitCode == 0, stderr.GetAwaiter().GetResult() + stdout.GetAwaiter().GetResult());
    }
}
