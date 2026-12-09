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
            if (OperatingSystem.IsWindows())
            {
                Assert.Equal(3, root.Length);
                var mapping = Assert.Single(WorkspaceDriveInspection.List().Where(m => m.Drive == root[..2]));
                Assert.Equal("ActiveOrUnavailableLease", mapping.State);
                Assert.NotNull(mapping.LeaseId);
                Assert.Equal(lease.PhysicalPath, mapping.PhysicalPath);
                Assert.Equal("WKS10", Assert.Throws<PublisherOperatorException>(() =>
                    WorkspaceDriveInspection.Release(mapping.Drive, mapping.LeaseId!.Value, true)).Code);
                lease.RequireMapping();
            }
            var child = Directory.CreateDirectory(Path.Combine(root, "source"));
            File.WriteAllText(Path.Combine(child.FullName, "fixture.txt"), "fixture");
            Assert.True(File.Exists(Path.Combine(root, "source", "fixture.txt")));
        }
        finally { lease.Delete(); }
        if (OperatingSystem.IsWindows()) Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void Private_lease_identity_must_match_and_active_handle_blocks_recovery()
    {
        if (!OperatingSystem.IsWindows()) return;
        var physical = OwnedWorkspace.Create(WorkspaceDriveLease.Prefix);
        try
        {
            Assert.True(WorkspaceDriveLease.TryIdentify(physical.FullName, out var id));
            Assert.Equal("UnverifiedLease", WorkspaceDriveLease.Observe(physical.FullName, id, "Y:"));
            using (var marker = WorkspaceDriveLease.Create(physical.FullName, "Y:"))
            {
                Assert.Equal("ActiveOrUnavailableLease", WorkspaceDriveLease.Observe(physical.FullName, id, "Y:"));
                Assert.Throws<PublisherOperatorException>(() => WorkspaceDriveLease.AcquireInactive(physical.FullName, id, "Y:"));
            }
            Assert.Equal("InactivePublisherLease", WorkspaceDriveLease.Observe(physical.FullName, id, "Y:"));
            using (var recovered = WorkspaceDriveLease.AcquireInactive(physical.FullName, id, "Y:")) { }
            Assert.Throws<PublisherOperatorException>(() => WorkspaceDriveLease.AcquireInactive(physical.FullName, id, "X:"));
            Assert.Throws<PublisherOperatorException>(() => WorkspaceDriveInspection.Release("Y:", id, false));
            Assert.True(Directory.Exists(physical.FullName));
        }
        finally { OwnedWorkspace.Delete(physical); }
    }

    [Theory]
    [InlineData("missing.cs", "")]
    [InlineData("", "changed.cs")]
    public void Incomplete_checkout_is_rejected_before_preparation(string deleted, string modified)
    {
        var failure = Assert.Throws<PublisherOperatorException>(() => TaggedCompositionInspector.RequireMaterialized(
            "fixture", (_, args) => args[0] == "ls-files" ? deleted : modified));
        Assert.Equal(deleted.Length != 0 ? "SRC11" : "SRC12", failure.Code);
        Assert.Contains(deleted.Length != 0 ? deleted : modified, failure.Message);
    }
}
