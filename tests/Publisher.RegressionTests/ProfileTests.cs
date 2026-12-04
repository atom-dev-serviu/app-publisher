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
            Success(RepositoryReference.Transform(new("example/landing"))), [DeploymentEnvironment.Staging])));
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
    public void Profile_requires_a_nonempty_distinct_selection_and_equality_is_order_independent()
    {
        var name = Success(ProfileName.Transform(new("landing")));
        var repo = Success(RepositoryReference.Transform(new("example/landing")));
        var staging = DeploymentEnvironment.Staging;
        var production = DeploymentEnvironment.Production;
        Assert.True(Profile.Transform(new(name, repo, [])).Match(Succ: _ => false, Fail: _ => true));
        Assert.True(Profile.Transform(new(name, repo, [staging, staging])).Match(Succ: _ => false, Fail: _ => true));
        var a = Success(Profile.Transform(new(name, repo, [staging, production])));
        var b = Success(Profile.Transform(new(name, repo, [production, staging])));
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, Success(Profile.Transform(new(name, repo, [production]))));
        Assert.True(Success(Profile.Transform(new(name, repo, [production]))).RequireEnvironment(staging)
            .Match(Succ: _ => false, Fail: _ => true));
    }

    [Theory]
    [InlineData("Staging")]
    [InlineData("Production")]
    public void Single_environment_is_persisted_and_the_other_is_not_created(string environment)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            int Run(params string[] args) => CommandLine.Run(args, output, error, root);
            Assert.Equal(2, Run("profile", "create", "landing", "example/landing"));
            Assert.False(Directory.Exists(root));
            Assert.Equal(2, Run("profile", "create", "landing", "example/landing", environment, environment));
            Assert.False(Directory.Exists(root));
            Assert.Equal(0, Run("profile", "create", "landing", "example/landing", environment));
            var other = environment == "Production" ? "Staging" : "Production";
            var directory = Path.Combine(root, "profile-landing");
            Assert.True(File.Exists(Path.Combine(directory, "profile.json")));
            Assert.True(File.Exists(Path.Combine(directory, environment.ToLowerInvariant() + ".json")));
            Assert.False(File.Exists(Path.Combine(directory, other.ToLowerInvariant() + ".json")));
            Assert.Equal(0, Run("profile", "bindings", "landing", environment));
            Assert.Equal(2, Run("profile", "bindings", "landing", other));
            Assert.Equal(2, Run("profile", "bind", "landing", other, "app", "Example", "/", "https://example.invalid/", @"C:\Apps\Other", "Pool"));
            Assert.False(File.Exists(Path.Combine(directory, other.ToLowerInvariant() + ".json")));
            error.GetStringBuilder().Clear();
            Assert.Equal(2, Run("prepare", "landing", "v0.1", other));
            Assert.Contains("environment is not configured", error.ToString());
            error.GetStringBuilder().Clear();
            Assert.Equal(2, Run("plan", "landing", "v0.1", other));
            Assert.Contains("environment is not configured", error.ToString());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Legacy_and_incomplete_profile_storage_is_rejected_without_implicit_migration()
    {
        var root = Directory.CreateTempSubdirectory("profile-legacy-");
        try
        {
            var legacy = Path.Combine(root.FullName, "profile-old.json");
            File.WriteAllText(legacy, """{"Name":"old","Repository":"example/old"}""");
            using var output = new StringWriter();
            using var error = new StringWriter();
            int Run(params string[] args) => CommandLine.Run(args, output, error, root.FullName);
            Assert.Equal(2, Run("profile", "get", "old"));
            Assert.Equal(2, Run("profile", "create", "old", "example/old", "Production"));
            Assert.True(File.Exists(legacy));
            Assert.False(Directory.Exists(Path.Combine(root.FullName, "profile-old")));
            Assert.Equal(0, Run("profile", "create", "new", "example/new", "Production"));
            File.Delete(Path.Combine(root.FullName, "profile-new", "production.json"));
            Assert.Equal(2, Run("profile", "get", "new"));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void Registration_survives_new_runtime_and_does_not_overwrite()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            Assert.Equal(0, CommandLine.Run(["profile", "create", "landing", "example/landing", "Staging"], stdout, stderr, root));
            Assert.Equal(2, CommandLine.Run(["profile", "create", "landing", "example/other", "Production"], stdout, stderr, root));
            var alg = new FileProfileRegistry(root).CreateAlgebra();
            var name = Success(ProfileName.Transform(new("landing")));
            Assert.Equal("example/landing", Success(GetProfile.Get(new(name)).Run(alg)).Profile.Repository.Value);
            Assert.Single(Success(ListProfiles.Get(new()).Run(alg)).Profiles);
            Assert.Equal(2, CommandLine.Run(["profile", "get", "missing"], stdout, stderr, root));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    [Fact]
    public void Profile_delete_previews_then_retires_without_deleting_backup_or_templates()
    {
        var root = Directory.CreateTempSubdirectory("publisher-profile-retire-");
        try
        {
            int Run(string[] args, out string stdout, out string stderr)
            {
                using var output = new StringWriter();
                using var error = new StringWriter();
                var exit = CommandLine.Run(args, output, error, root.FullName);
                stdout = output.ToString();
                stderr = error.ToString();
                return exit;
            }
            Assert.Equal(0, Run(["profile", "create", "demo", "example/demo", "Staging"], out _, out _));
            var directory = Path.Combine(root.FullName, "profile-demo");
            var templates = Path.Combine(directory, "configuration-templates", "Staging");
            Directory.CreateDirectory(templates);
            File.WriteAllText(Path.Combine(templates, "owner.txt"), "operator-owned");
            Assert.Equal(0, Run(["profile", "delete", "demo"], out var preview, out _));
            Assert.Contains("Preview only", preview);
            Assert.True(Directory.Exists(directory));
            Assert.Equal(2, Run(["profile", "delete", "demo", "--allow-unresolved"], out _, out _));
            Assert.Equal(2, Run(["profile", "delete", "../escape", "--apply"], out _, out _));
            Assert.Equal(0, Run(["profile", "delete", "demo", "--apply"], out var result, out _));
            Assert.Contains("Backup:", result);
            Assert.False(Directory.Exists(directory));
            var backup = Assert.Single(Directory.GetDirectories(root.FullName, ".retired-profile-demo-*"));
            Assert.Equal("operator-owned", File.ReadAllText(Path.Combine(backup, "configuration-templates", "Staging", "owner.txt")));
            Assert.Equal(2, Run(["profile", "delete", "demo", "--apply"], out _, out _));
            Assert.Equal(0, Run(["profile", "create", "demo", "example/demo", "Staging"], out _, out _));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void Profile_delete_refuses_linked_profile_without_touching_it()
    {
        var root = Directory.CreateTempSubdirectory("publisher-profile-retire-link-");
        try
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            Assert.Equal(0, CommandLine.Run(["profile", "create", "demo", "example/demo", "Staging"], output, error, root.FullName));
            var directory = Path.Combine(root.FullName, "profile-demo");
            var outside = Directory.CreateDirectory(Path.Combine(root.FullName, "outside"));
            try
            {
                Directory.CreateSymbolicLink(Path.Combine(directory, "linked"), outside.FullName);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
            {
                return;
            }
            Assert.Equal(2, CommandLine.Run(["profile", "delete", "demo", "--apply"], output, error, root.FullName));
            Assert.True(Directory.Exists(directory));
        }
        finally { root.Delete(true); }
    }

}
