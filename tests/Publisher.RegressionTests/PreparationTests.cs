using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Preparation;
using Publisher.Work.Preparation.Features;
using Publisher.Work.Profiles;
using Publisher.Work.Sources;

namespace Publisher.RegressionTests;

public sealed class PreparationTests
{
    private static readonly string Sha = new('a', 40);
    private static readonly string Digest = new('b', 64);
    private static T Success<T>(Fin<T> result) => result.Match(Succ: v => v, Fail: e => throw new InvalidOperationException(e.ToString()));
    private static ImmutableArray<ArtifactFileObservation> Files =>
        [new("web.config", Digest, 10), new("Hosting.dll", Digest, 10), new("Hosting.deps.json", Digest, 10), new("Hosting.runtimeconfig.json", Digest, 10)];

    [Fact]
    public void Artifact_manifest_requires_real_publish_shape_and_unambiguous_paths()
    {
        Assert.True(ArtifactManifest.Transform(new(Files)).Match(Succ: _ => true, Fail: _ => false));
        foreach (var bad in new[] { Files.RemoveAt(0), Files.Add(new("HOSTING.dll", Digest, 10)),
            Files.Add(new("../escape", Digest, 10)), Files.Add(new("file", "bad", 0)) })
            Assert.True(ArtifactManifest.Transform(new(bad)).Match(Succ: _ => false, Fail: _ => true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Preparation_is_deferred_complete_and_stops_after_failed_build(bool failSecond)
    {
        var name = Success(ProfileName.Transform(new("example")));
        var repository = Success(RepositoryReference.Transform(new("example/composition")));
        var profile = Success(Profile.Transform(new(name, repository, [DeploymentEnvironment.Staging])));
        var tag = Success(PublicationTag.Transform(new("v0.1")));
        var path = Path.Combine(Path.GetTempPath(), "publisher-synthetic-" + Guid.NewGuid().ToString("N"));
        var observation = new VerifiedCompositionObservation(Sha, Sha,
            new AppHostObservation([new("app-a", "services/a/A.Hosting.csproj", "/readyz", [], []),
                new("app-b", "products/b/B.Hosting.csproj", "/healthz", ["app-a"], [])]),
            [new("services/a", "example/a", Sha, Sha, true), new("products/b", "example/b", Sha, Sha, true)],
            [new("services/a", "v0.1", Sha, Sha), new("products/b", "v0.1", Sha, Sha)]);
        var calls = new List<string>();
        var profiles = new ProfileAlgebra(_ => IO.lift(() => false),
            _ => IO.lift(() => LanguageExt.Prelude.Some(profile)),
            () => IO.lift(() => ImmutableArray.Create(profile)));
        var sources = new SourceAlgebra(profiles, _ => IO.lift(() => ImmutableArray.Create(new RemoteTagObservation("v0.1", Sha, null))));
        var runtime = new PreparationAlgebra(sources,
            _ => IO.lift(() => new SourceWorkspaceObservation(Guid.NewGuid(), path, observation)),
            (w, a, e) => IO.lift(() => { calls.Add(a.Resource.Value + ":restore"); return LanguageExt.Prelude.unit; }),
            (w, a, e) => IO.lift(() =>
            {
                calls.Add(a.Resource.Value + ":build");
                if (failSecond && a.Resource.Value == "app-b") throw new InvalidOperationException("synthetic build failure");
                return LanguageExt.Prelude.unit;
            }),
            (w, a, e) => IO.lift(() =>
            {
                calls.Add(a.Resource.Value + ":publish");
                return new ArtifactObservation(a.Resource.Value, Path.Combine(w.Directory.Value, "artifacts", a.Resource.Value), e.Value, Files);
            }));
        var effect = PrepareComposition.Get(new(name, tag, DeploymentEnvironment.Staging));
        Assert.Empty(calls);
        var result = effect.Run(runtime);
        if (failSecond)
        {
            Assert.True(result.Match(Succ: _ => false, Fail: _ => true));
            Assert.Equal(new[] { "app-a:restore", "app-a:build", "app-a:publish", "app-b:restore", "app-b:build" }, calls);
        }
        else
        {
            Assert.Equal(2, Success(result).Preparation.Applications.Count());
            Assert.Equal(new[] { "app-a:restore", "app-a:build", "app-a:publish", "app-b:restore", "app-b:build", "app-b:publish" }, calls);
        }
        Assert.False(Directory.Exists(path)); // no fake realization writes to any destination
    }
}
