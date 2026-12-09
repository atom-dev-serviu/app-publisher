using System.Diagnostics;
using Publisher.Grounding;
using Publisher.Hosting;

namespace Publisher.RegressionTests;

public sealed class PublisherLocalConfigurationTests
{
    [Fact]
    public void Reads_yaml_scalar_mapping_and_windows_paths()
    {
        var config = PublisherLocalConfiguration.Parse("""
            # local settings
            first-port: 45100
            git-path: 'C:\Program Files\Git\cmd\git.exe'
            node-path: .publisher/Tools
            """);
        Assert.Equal(45100, config.FirstPort);
        Assert.Equal(@"C:\Program Files\Git\cmd\git.exe", config.GitPath);
        Assert.Equal(".publisher/Tools", config.NodePath);
        Assert.Equal(PublisherLocalConfiguration.Empty, PublisherLocalConfiguration.Parse("# empty\n"));
    }

    [Theory]
    [InlineData("first-port: 10")]
    [InlineData("first-port: 45100\nfirst-port: 45101")]
    [InlineData("git-path: [a, b]")]
    [InlineData("password: github_pat_DO_NOT_PRINT")]
    [InlineData("root: 'C:/other'")]
    [InlineData("apply: true")]
    [InlineData("first-port: 45100\n---\nfirst-port: 45101")]
    public void Rejects_invalid_configuration_without_echoing_arbitrary_values(string yaml)
    {
        var failure = Assert.Throws<PublisherOperatorException>(() => PublisherLocalConfiguration.Parse(yaml));
        Assert.DoesNotContain("github_pat_DO_NOT_PRINT", failure.Message);
    }

    [Fact]
    public void Explicit_initialization_creates_private_template_without_overwriting()
    {
        var root = Directory.CreateTempSubdirectory("publisher-config-");
        try
        {
            Assert.Equal(PublisherLocalConfiguration.Empty, PublisherLocalConfiguration.Read(root.FullName));
            Assert.False(Directory.Exists(Path.Combine(root.FullName, ".publisher")));
            Assert.True(PublisherLocalConfiguration.Initialize(root.FullName));
            Assert.Equal(PublisherLocalConfiguration.Empty, PublisherLocalConfiguration.Read(root.FullName));
            var path = PublisherLocalConfiguration.ConfigPath(root.FullName);
            File.WriteAllText(path, "first-port: 45102\n");
            Assert.False(PublisherLocalConfiguration.Initialize(root.FullName));
            Assert.Equal(45102, PublisherLocalConfiguration.Read(root.FullName).FirstPort);
            Assert.Equal("first-port: 45102\n", File.ReadAllText(path));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void Tools_resolve_relative_to_root_and_only_change_child_environment()
    {
        var root = Directory.CreateTempSubdirectory("publisher-tools-");
        try
        {
            var gitDir = Directory.CreateDirectory(Path.Combine(root.FullName, "Git Tools"));
            var nodeDir = Directory.CreateDirectory(Path.Combine(root.FullName, ".publisher", "Tools"));
            var git = Path.Combine(gitDir.FullName, OperatingSystem.IsWindows() ? "git.exe" : "git");
            var node = Path.Combine(nodeDir.FullName, OperatingSystem.IsWindows() ? "node.exe" : "node");
            var npm = Path.Combine(nodeDir.FullName, OperatingSystem.IsWindows() ? "npm.cmd" : "npm");
            File.WriteAllText(git, "");
            File.WriteAllText(node, "");
            File.WriteAllText(npm, "");
            var tools = PublisherToolchain.Resolve(root.FullName, "Git Tools", Path.Combine(".publisher", "Tools"));
            Assert.Equal(git, tools.GitExecutable);
            Assert.Equal(nodeDir.FullName, tools.NodeDirectory);
            var before = Environment.GetEnvironmentVariable("PATH");
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
            tools.ConfigureBuild(start);
            var child = start.Environment["PATH"]!.Split(Path.PathSeparator);
            Assert.Equal(nodeDir.FullName, child[0]);
            Assert.Equal(gitDir.FullName, child[1]);
            Assert.Equal(before, Environment.GetEnvironmentVariable("PATH"));
            Assert.Equal("1", start.Environment["MSBUILDDISABLENODEREUSE"]);
            File.Delete(npm);
            Assert.Equal("CFG04", Assert.Throws<PublisherOperatorException>(() =>
                PublisherToolchain.Resolve(root.FullName, git, node)).Code);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void Default_root_and_cli_overrides_are_selected_before_credentials()
    {
        Assert.Equal(@"C:\Serviu\Publishing", StandaloneLocalOptions.ResolveRoot(null, @"C:\Serviu\Publishing").Value);
        Assert.Equal(@"D:\Other", StandaloneLocalOptions.ResolveRoot(@"D:\Other", @"C:\Serviu\Publishing").Value);
        Assert.Equal("ARG02", Assert.Throws<PublisherOperatorException>(() =>
            StandaloneLocalOptions.Parse([], true, @"C:\publisher-nonexistent-fixture")).Code);
        Assert.Equal("ARG04", Assert.Throws<PublisherOperatorException>(() =>
            StandaloneLocalOptions.Parse(["--root", @"C:\One", "--root", @"C:\Two"], true, @"C:\Serviu")).Code);
        if (!OperatingSystem.IsWindows()) return;
        var root = Directory.CreateTempSubdirectory("publisher-config-cli-");
        try
        {
            PublisherLocalConfiguration.Initialize(root.FullName);
            File.WriteAllText(PublisherLocalConfiguration.ConfigPath(root.FullName), "first-port: 45100\n");
            var fromFile = StandaloneLocalOptions.Parse([], true, root.FullName);
            Assert.Equal(root.FullName, fromFile.Root.Value);
            Assert.Equal(45100, fromFile.FirstPort);
            Assert.False(fromFile.Apply);
            var overridden = StandaloneLocalOptions.Parse(["--first-port", "45123", "--apply"], true, root.FullName);
            Assert.Equal(45123, overridden.FirstPort);
            Assert.True(overridden.Apply);
        }
        finally { root.Delete(true); }
    }
}
