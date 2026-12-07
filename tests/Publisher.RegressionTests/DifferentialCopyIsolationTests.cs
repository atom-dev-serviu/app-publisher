using System.Security.Cryptography;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;

namespace Publisher.RegressionTests;

public sealed partial class DifferentialPlanningTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Real_new_product_copy_never_writes_to_any_of_four_conserved_directories(bool occupied)
    {
        var fixture = Directory.CreateTempSubdirectory("publisher-diff-copy-");
        try
        {
            var retained = Shared.Select(owner =>
            {
                var directory = Directory.CreateDirectory(
                    Path.Combine(fixture.FullName, owner.Resource)).FullName;
                File.WriteAllText(Path.Combine(directory, "old.dll"), "installed:" + owner.Commit);
                File.WriteAllText(Path.Combine(directory, "appsettings.Staging.json"),
                    "{\"Protected\":\"owner-value\"}");
                return (Directory: directory, Files: Directory.GetFiles(directory)
                    .ToDictionary(Path.GetFileName,
                        file => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))));
            }).ToArray();

            var newSource = Directory.CreateDirectory(
                Path.Combine(fixture.FullName, "new-product-source")).FullName;
            var newDestination = Directory.CreateDirectory(
                Path.Combine(fixture.FullName, Management.Resource)).FullName;
            foreach (var (name, body) in ActualFiles)
                File.WriteAllText(Path.Combine(newSource, name), body);
            var manifest = Require(ArtifactManifest.Transform(new(ActualManifest())));
            var materializer = new VerifiedArtifactMaterializer(newSource, newDestination, manifest);
            if (occupied)
            {
                File.WriteAllText(Path.Combine(newDestination, "unowned.txt"), "keep");
                Assert.ThrowsAny<IOException>(materializer.Copy);
                Assert.Equal("keep", File.ReadAllText(Path.Combine(newDestination, "unowned.txt")));
            }
            else
            {
                materializer.Copy();
                materializer.VerifyInstalled();
                File.WriteAllText(Path.Combine(newDestination, "appsettings.Staging.json"),
                    "{\"Protected\":\"updated-by-operator\"}");
                materializer.VerifyAfterConfiguration(DeploymentEnvironment.Staging);
                Assert.True(File.Exists(Path.Combine(newDestination, "synthetic.dll")));
            }

            // This is a physical byte-for-byte assertion. Neither state-model
            // similarity nor mock effect counters alone prove non-interference.
            foreach (var (directory, files) in retained)
            {
                Assert.Equal(files.Keys.OrderBy(x => x, StringComparer.Ordinal),
                    Directory.GetFiles(directory).Select(Path.GetFileName)
                        .OrderBy(x => x, StringComparer.Ordinal));
                foreach (var (name, originalSha) in files)
                {
                    var now = Convert.ToHexString(SHA256.HashData(
                        File.ReadAllBytes(Path.Combine(directory, name!))));
                    Assert.Equal(originalSha, now);
                }
            }
        }
        finally { fixture.Delete(recursive: true); }
    }
}
