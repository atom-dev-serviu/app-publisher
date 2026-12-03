using LanguageExt;
using Publisher.Grounding;
using Publisher.Hosting;
using Publisher.Spaces.Definitions;
using Publisher.Work.Profiles;
using Publisher.Work.Profiles.Features;

namespace Publisher.RegressionTests;

public sealed class ProfileTests
{
    private static T Success<T>(Fin<T> value) => value.Match(
        Succ: v => v, Fail: e => throw new InvalidOperationException(e.ToString()));

    [Theory]
    [InlineData("")]
    [InlineData("../escape")]
    [InlineData("UPPER")]
    [InlineData("a/b")]
    public void Invalid_names_are_rejected(string value) =>
        Assert.True(ProfileName.Transform(new(value)).Match(Succ: _ => false, Fail: _ => true));

    [Theory]
    [InlineData("https://github.com/o/r")]
    [InlineData("owner/..")]
    [InlineData("token@owner/repo")]
    [InlineData("owner/repo.git")]
    public void Invalid_references_are_rejected(string value) =>
        Assert.True(RepositoryReference.Transform(new(value)).Match(Succ: _ => false, Fail: _ => true));

    [Fact]
    public void Repository_reference_equality_is_case_insensitive()
    {
        var a = Success(RepositoryReference.Transform(new("Example/Project")));
        var b = Success(RepositoryReference.Transform(new("example/project")));
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(a == b);
    }

    [Fact]
    public void Create_is_deferred_and_duplicate_is_rejected()
    {
        var p = Success(Profile.Transform(new(
            Success(ProfileName.Transform(new("landing"))),
            Success(RepositoryReference.Transform(new("example/landing"))))));
        int calls = 0;
        var runtime = new ProfileAlgebra(
            _ => IO.lift(() => ++calls == 1),
            _ => IO.lift(() => Option<Profile>.None),
            () => IO.lift(() => System.Collections.Immutable.ImmutableArray<Profile>.Empty));
        var effect = CreateProfile.Get(new(p));
        Assert.Equal(0, calls);
        Assert.Equal(p, Success(effect.Run(runtime)).Profile);
        Assert.True(effect.Run(runtime).Match(Succ: _ => false, Fail: _ => true));
        Assert.Equal(2, calls);
        Assert.True(GetProfile.Get(new(p.Name)).Run(runtime).Match(Succ: _ => false, Fail: _ => true));
    }

    [Fact]
    public void Registration_survives_new_runtime_and_does_not_overwrite()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            Assert.Equal(0, CommandLine.Run(["profile", "create", "landing", "example/landing"], stdout, stderr, root));
            Assert.Equal(2, CommandLine.Run(["profile", "create", "landing", "example/other"], stdout, stderr, root));
            var alg = new FileProfileRegistry(root).CreateAlgebra();
            var name = Success(ProfileName.Transform(new("landing")));
            Assert.Equal("example/landing", Success(GetProfile.Get(new(name)).Run(alg)).Profile.Repository.Value);
            Assert.Single(Success(ListProfiles.Get(new()).Run(alg)).Profiles);
            Assert.Equal(2, CommandLine.Run(["profile", "get", "missing"], stdout, stderr, root));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
