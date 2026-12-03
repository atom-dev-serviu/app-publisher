using System.Security.Cryptography;
using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.RegressionTests;

public sealed class MaterializationTests
{
    private static ArtifactManifest Manifest(string source)
    {
        var files = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Select(path =>
            new ArtifactFileObservation(Path.GetRelativePath(source, path).Replace('\\','/'),
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), new FileInfo(path).Length));
        return ArtifactManifest.Transform(new(System.Collections.Immutable.ImmutableArray.CreateRange(files))).Match(
            Succ: v => v, Fail: e => throw new InvalidOperationException(e.ToString()));
    }

    [Theory]
    [InlineData("success")]
    [InlineData("occupied")]
    [InlineData("source-drift")]
    [InlineData("destination-drift")]
    [InlineData("unexpected")]
    public void Copy_and_recovery_preserve_only_proven_owned_content(string scenario)
    {
        var root = Directory.CreateTempSubdirectory("publisher-copy-");
        try
        {
            var source = Directory.CreateDirectory(Path.Combine(root.FullName, "source")).FullName;
            var target = Directory.CreateDirectory(Path.Combine(root.FullName, "target")).FullName;
            Directory.CreateDirectory(Path.Combine(source, "wwwroot"));
            foreach (var file in new[] { "web.config", "App.dll", "App.deps.json", "App.runtimeconfig.json", "wwwroot/fixture.txt" })
                File.WriteAllText(Path.Combine(source, file), "fixture:" + file);
            var materializer = new VerifiedArtifactMaterializer(source, target, Manifest(source));
            if (scenario == "occupied")
            {
                File.WriteAllText(Path.Combine(target, "foreign.txt"), "keep");
                Assert.ThrowsAny<IOException>(materializer.Copy);
                Assert.Equal("keep", File.ReadAllText(Path.Combine(target, "foreign.txt")));
                return;
            }
            if (scenario == "source-drift")
            {
                File.WriteAllText(Path.Combine(source, "App.dll"), "changed");
                Assert.ThrowsAny<IOException>(materializer.Copy);
                Assert.Empty(Directory.EnumerateFileSystemEntries(target));
                return;
            }
            materializer.Copy();
            materializer.VerifyInstalled();
            Assert.Throws<InvalidOperationException>(materializer.Copy);
            if (scenario == "destination-drift") File.WriteAllText(Path.Combine(target, "App.dll"), "changed");
            if (scenario == "unexpected") File.WriteAllText(Path.Combine(target, "foreign.txt"), "keep");
            if (scenario is "destination-drift" or "unexpected")
            {
                Assert.ThrowsAny<IOException>(materializer.Recover);
                Assert.True(File.Exists(Path.Combine(target, "web.config")));
                return;
            }
            materializer.Recover();
            Assert.True(Directory.Exists(target));
            Assert.Empty(Directory.EnumerateFileSystemEntries(target));
            Assert.True(File.Exists(Path.Combine(source, "App.dll")));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void Owner_handoff_allows_only_the_selected_settings_file_to_change()
    {
        var root = Directory.CreateTempSubdirectory("publisher-handoff-");
        try
        {
            var source = Directory.CreateDirectory(Path.Combine(root.FullName, "source")).FullName;
            var target = Directory.CreateDirectory(Path.Combine(root.FullName, "target")).FullName;
            foreach (var name in new[] { "web.config", "App.dll", "App.deps.json", "App.runtimeconfig.json", "appsettings.Staging.json" })
                File.WriteAllText(Path.Combine(source, name), name == "appsettings.Staging.json" ? "{}" : name);
            var materializer = new VerifiedArtifactMaterializer(source, target, Manifest(source));
            materializer.Copy();
            File.WriteAllText(Path.Combine(target, "appsettings.Staging.json"), """{"Example":"owner-managed-fixture"}""");
            materializer.VerifyAfterConfiguration(DeploymentEnvironment.Staging);
            Assert.ThrowsAny<IOException>(materializer.VerifyInstalled);
            Assert.ThrowsAny<IOException>(materializer.Recover);
            File.WriteAllText(Path.Combine(target, "App.dll"), "changed");
            Assert.ThrowsAny<IOException>(() => materializer.VerifyAfterConfiguration(DeploymentEnvironment.Staging));
            Assert.Contains("owner-managed-fixture", File.ReadAllText(Path.Combine(target, "appsettings.Staging.json")));
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData("/https:example.invalid")]
    [InlineData("/http:other")]
    [InlineData("//example.invalid")]
    public void Health_route_cannot_replace_the_authorized_base_address(string path) =>
        Assert.True(HealthCheckPath.Transform(new(path)).IsFail);

    [Theory]
    [InlineData("NUL.dll")]
    [InlineData("COM1.txt")]
    [InlineData("folder/PRN")]
    [InlineData("foo~1/file")]
    [InlineData("folder/../file")]
    [InlineData("file:stream")]
    public void Unsafe_windows_artifact_components_reject(string path) =>
        Assert.True(ArtifactFile.Transform(new(path, new string('a',64), 1)).IsFail);
}
