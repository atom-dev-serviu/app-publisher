using Publisher.Grounding;

namespace Publisher.RegressionTests;

public sealed class SourceWorkspaceDriveTests
{
    [Fact]
    public void Source_workspace_exposes_short_windows_path_and_cleans_owned_content()
    {
        var lease = SourceWorkspaceDrive.Create();
        var root = lease.Directory.FullName;
        try
        {
            lease.RequireMapping();
            if (OperatingSystem.IsWindows()) Assert.Equal(3, root.Length);
            var child = Directory.CreateDirectory(Path.Combine(root, "source"));
            File.WriteAllText(Path.Combine(child.FullName, "fixture.txt"), "fixture");
            Assert.True(File.Exists(Path.Combine(root, "source", "fixture.txt")));
        }
        finally { lease.Delete(); }
        if (OperatingSystem.IsWindows()) Assert.False(Directory.Exists(root));
    }

    [Theory]
    [InlineData("missing.cs", "")]
    [InlineData("", "changed.cs")]
    public void Incomplete_checkout_is_rejected_before_preparation(string deleted, string modified)
    {
        Assert.Throws<InvalidDataException>(() => TaggedCompositionInspector.RequireMaterialized(
            "fixture", (_, args) => args[0] == "ls-files" ? deleted : modified));
    }
}
