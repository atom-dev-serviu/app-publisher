using System.Diagnostics;
using Publisher.Grounding;

namespace Publisher.RegressionTests;

public sealed class NuGetBuildCredentialsTests
{
    [Fact]
    public void Explicit_credentials_are_scoped_to_restore_process_environment()
    {
        using var credentials = new NuGetBuildCredentials();
        Assert.True(credentials.TryAdd("serviu_private", "fixture", "synthetic-token"));
        Assert.True(credentials.TryAdd("second-feed", "fixture2", "synthetic-token2"));
        const string key = "NuGetPackageSourceCredentials_serviu_private";
        var parent = Environment.GetEnvironmentVariable(key);
        var restore = new ProcessStartInfo("dotnet");
        restore.ArgumentList.Add("restore");
        restore.Environment[key] = "inherited";
        credentials.Configure(restore, "restore");
        Assert.Equal("Username=fixture;Password=synthetic-token;ValidAuthenticationTypes=Basic", restore.Environment[key]);
        Assert.Equal("Username=fixture2;Password=synthetic-token2;ValidAuthenticationTypes=Basic",
            restore.Environment["NuGetPackageSourceCredentials_second-feed"]);
        Assert.Contains("--disable-build-servers", restore.ArgumentList);
        Assert.Equal("1", restore.Environment["MSBUILDDISABLENODEREUSE"]);
        Assert.DoesNotContain(restore.ArgumentList, x => x.Contains("synthetic-token"));
        foreach (var operation in new[] { "build", "publish" })
        {
            var start = new ProcessStartInfo("dotnet");
            start.Environment[key] = "inherited";
            start.Environment["NuGetPackageSourceCredentials_second-feed"] = "inherited";
            credentials.Configure(start, operation);
            Assert.False(start.Environment.ContainsKey(key));
            Assert.False(start.Environment.ContainsKey("NuGetPackageSourceCredentials_second-feed"));
        }
        Assert.Equal(parent, Environment.GetEnvironmentVariable(key));
    }

    [Fact]
    public void Empty_credentials_keep_legacy_inherited_environment()
    {
        using var credentials = new NuGetBuildCredentials();
        var start = new ProcessStartInfo("dotnet");
        start.Environment["NuGetPackageSourceCredentials_fixture"] = "inherited";
        credentials.Configure(start, "restore");
        Assert.Equal("inherited", start.Environment["NuGetPackageSourceCredentials_fixture"]);
        Assert.Empty(start.ArgumentList);
    }

    [Fact]
    public void Invalid_values_and_duplicate_sources_are_rejected()
    {
        using var credentials = new NuGetBuildCredentials();
        Assert.False(credentials.TryAdd("bad feed", "user", "token"));
        Assert.False(credentials.TryAdd("feed", "user;Password=injected", "token"));
        Assert.False(credentials.TryAdd("feed", "user", "token;Username=injected"));
        Assert.False(credentials.TryAdd("feed", "user", null));
        Assert.True(credentials.TryAdd("feed", "user", "token"));
        Assert.False(credentials.TryAdd("FEED", "user", "other"));
        credentials.Dispose();
        Assert.Throws<ObjectDisposedException>(() => credentials.Configure(new ProcessStartInfo("dotnet"), "restore"));
    }
}
