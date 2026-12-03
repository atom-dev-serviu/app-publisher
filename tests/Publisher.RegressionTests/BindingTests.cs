using Publisher.Hosting;
using Publisher.Spaces.Definitions;

namespace Publisher.RegressionTests;

public sealed class BindingTests
{
    [Fact]
    public void Environments_form_exactly_the_agreed_closed_selection()
    {
        Assert.Equal(new[] { "Staging", "Production" }, DeploymentEnvironment.All.Select(x => x.Value).ToArray());
        Assert.True(DeploymentEnvironment.Transform(new("Laboratory")).Match(Succ: _ => false, Fail: _ => true));
        Assert.True(DeploymentEnvironment.Transform(new("Staging")).Match(Succ: e => e == DeploymentEnvironment.Staging, Fail: _ => false));
    }

    [Theory]
    [InlineData("site", "/../escape")]
    [InlineData("site", "/nested//app")]
    [InlineData("", "/")]
    public void Rejects_invalid_iis_identity(string site, string path) =>
        Assert.True(IisApplicationReference.Transform(new(site, path)).Match(Succ: _ => false, Fail: _ => true));

    [Theory]
    [InlineData("https://user:password@example.invalid/")]
    [InlineData("https://example.invalid/?token=example")]
    [InlineData("file:///tmp")]
    public void Rejects_unsafe_base_address(string url) =>
        Assert.True(ApplicationBaseAddress.Transform(new(url)).Match(Succ: _ => false, Fail: _ => true));

    [Fact]
    public void Bindings_are_scoped_by_profile_and_environment_and_do_not_overwrite()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int Run(params string[] args) => CommandLine.Run(args, stdout, stderr, root);
            Assert.Equal(2, Run("profile", "bind", "landing", "Staging", "identity", "Example", "/identity", "http://localhost/identity", @"C:\Apps\Staging\Identity", "StagePool"));
            Assert.Equal(0, Run("profile", "create", "landing", "example/landing", "Staging", "Production"));
            Assert.Equal(0, Run("profile", "bind", "landing", "Staging", "identity", "Example", "/identity", "http://localhost/identity", @"C:\Apps\Staging\Identity", "StagePool"));
            Assert.Equal(2, Run("profile", "bind", "landing", "Staging", "identity", "Other", "/", "http://localhost/other", @"C:\Apps\Staging\Other", "OtherPool"));
            Assert.Equal(0, Run("profile", "bind", "landing", "Production", "identity", "Production Site", "/identity", "https://example.invalid/identity", @"D:\Apps\Production\Identity", "ProdPool"));
            stdout.GetStringBuilder().Clear();
            Assert.Equal(0, Run("profile", "bindings", "landing", "Staging"));
            Assert.Contains("identity\tExample\t/identity\thttp://localhost/identity/", stdout.ToString());
            Assert.Contains(@"C:\Apps\Staging\Identity", stdout.ToString());
            Assert.Contains("StagePool", stdout.ToString());
            Assert.DoesNotContain("Production Site", stdout.ToString());
            Assert.DoesNotContain("ProdPool", stdout.ToString());
            var directory = Path.Combine(root, "profile-landing");
            Assert.True(File.Exists(Path.Combine(directory, "staging.json")));
            Assert.True(File.Exists(Path.Combine(directory, "production.json")));
            Assert.Contains("StagePool", File.ReadAllText(Path.Combine(directory, "staging.json")));
            Assert.Contains("ProdPool", File.ReadAllText(Path.Combine(directory, "production.json")));
            Assert.Equal(2, Run("profile", "bind", "landing", "Staging", "extra", "Other", "/", "http://localhost/extra",
                @"C:\Apps\Staging\Identity\Child", "ExtraPool"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
