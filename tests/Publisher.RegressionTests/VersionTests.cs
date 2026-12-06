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

    [Theory]
    [InlineData("v1.0.0.0")]
    [InlineData("v1.0.0.0-preview.1")]
    [InlineData("v1.0.0.0-beta.2")]
    [InlineData("v1.0.0.0-custom-lab.0")]
    [InlineData("v0.1")]
    [InlineData("v0.1.2")]
    public void Accepts_four_segments_and_optional_context_or_legacy_stable_tags(string value) =>
        Assert.Equal(value, Tag(value).Value);

    [Theory]
    [InlineData("v1.0.0.0-preview")]
    [InlineData("v1.0.0.0-preview.01")]
    [InlineData("v1.0.0.0-preview.-1")]
    [InlineData("v1.0.0.0-preview.2147483648")]
    [InlineData("v1.0.0.2147483648")]
    [InlineData("v1.0.0-preview.1")]
    [InlineData("v1.0.0.0-Preview.1")]
    [InlineData("v1.0.0.0.0")]
    [InlineData("v1.0.0.0+build")]
    public void Rejects_incomplete_or_noncanonical_contexts_and_overflow(string value) =>
        Assert.True(PublicationTag.Transform(new(value)).IsFail);

    [Fact]
    public void Contextual_versions_select_numeric_latest_without_lexical_ordering()
    {
        ImmutableArray<RemoteTagObservation> observed =
        [
            new("v1.0.0.0-preview.2", A, null),
            new("v1.0.0.0-preview.10", A, B),
            new("v1.0.0.0-preview.9", B, null),
            new("v0.9.9.9", B, null)
        ];
        var accepted = Success(ResolvedPublicationTag.Transform(new(Repository, Tag("v1.0.0.0-preview.10"), observed)));
        Assert.Equal(B, accepted.TargetObject.Value);
        Assert.True(ResolvedPublicationTag.Transform(new(Repository, Tag("v1.0.0.0-preview.2"), observed)).IsFail);
    }

    [Theory]
    [InlineData("v1.0.0.0-preview.10", "v1.0.0.0-beta.1")]
    [InlineData("v1.0.0.0-beta.10", "v1.0.0.0-rc.1")]
    [InlineData("v1.0.0.0-rc.10", "v1.0.0.0")]
    [InlineData("v1.0.0.0", "v1.0.0.1-preview.1")]
    [InlineData("v1.0.0.9", "v1.0.1.0")]
    [InlineData("v1.0.9.9", "v1.1.0.0")]
    [InlineData("v1.9.9.9", "v2.0.0.0")]
    [InlineData("v1.0.0.0-lab.2", "v1.0.0.0-lab.10")]
    public void Precedence_is_independent_of_tag_identity(string older, string newer)
    {
        Assert.True(Tag(newer).ComparePrecedence(Tag(older)).Match(Some: n => n > 0, None: () => false));
        Assert.True(Tag(older).ComparePrecedence(Tag(newer)).Match(Some: n => n < 0, None: () => false));
        ImmutableArray<RemoteTagObservation> observed = [new(older, A, null), new(newer, B, null)];
        Assert.Equal(B, Success(ResolvedPublicationTag.Transform(new(Repository, Tag(newer), observed))).TargetObject.Value);
        Assert.True(ResolvedPublicationTag.Transform(new(Repository, Tag(older), observed)).IsFail);
    }

    [Fact]
    public void Unknown_contexts_are_not_silently_ordered_and_stable_supersedes_them()
    {
        var left = Tag("v1.0.0.0-lab.1");
        var right = Tag("v1.0.0.0-preview.1");
        Assert.True(left.ComparePrecedence(right).IsNone);
        Assert.True(right.ComparePrecedence(left).IsNone);
        ImmutableArray<RemoteTagObservation> observed = [new(left.Value, A, null), new(right.Value, B, null)];
        Assert.True(ResolvedPublicationTag.Transform(new(Repository, left, observed)).IsFail);
        Assert.True(ResolvedPublicationTag.Transform(new(Repository, right, observed)).IsFail);
        Assert.Equal(A, Success(ResolvedPublicationTag.Transform(new(Repository, Tag("v1.0.0.0"),
            observed.Add(new("v1.0.0.0", A, null))))).TargetObject.Value);
    }

    [Fact]
    public void Legacy_aliases_keep_exact_identity_and_are_ambiguous_at_equal_precedence()
    {
        var legacy = Tag("v1.0");
        var canonical = Tag("v1.0.0.0");
        Assert.NotEqual(legacy, canonical);
        Assert.True(legacy.ComparePrecedence(canonical).Match(Some: n => n == 0, None: () => false));
        Assert.True(ResolvedPublicationTag.Transform(new(Repository, canonical,
            [new(legacy.Value, A, null), new(canonical.Value, B, null)])).IsFail);
    }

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
