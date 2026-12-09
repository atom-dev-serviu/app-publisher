using Publisher.Grounding;

namespace Publisher.RegressionTests;

public sealed class WorkspaceCleanupTests
{
    [Fact]
    public void Cleanup_failure_records_warning_instead_of_inventing_verified_cleanup()
    {
        var phases = new List<string>();
        var warnings = new List<string>();
        bool released = false;
        WorkspaceCleanup.Complete(() => throw new IOException("private-secret"),
            () => released = true, phases.Add, warnings.Add, () => ["fixture-workspace"]);
        Assert.True(released);
        Assert.Equal(new[] { "WorkspaceCleanupStarted", "WorkspaceCleanupWarning" }, phases);
        Assert.Contains("APP28", Assert.Single(warnings));
        Assert.Contains("fixture-workspace", warnings[0]);
        Assert.DoesNotContain("private-secret", warnings[0]);
    }

    [Fact]
    public void Failed_warning_persistence_is_not_ignored()
    {
        Assert.Throws<IOException>(() => WorkspaceCleanup.Complete(
            () => throw new IOException("cleanup"), () => { },
            phase => { if (phase == "WorkspaceCleanupWarning") throw new IOException("journal"); },
            _ => { }, () => []));
    }

    [Fact]
    public void Successful_cleanup_does_not_emit_a_warning()
    {
        var phases = new List<string>();
        var warnings = new List<string>();
        WorkspaceCleanup.Complete(() => { }, () => throw new InvalidOperationException("Unexpected release"),
            phases.Add, warnings.Add, () => []);
        Assert.Equal(new[] { "WorkspaceCleanupStarted", "WorkspaceCleanupVerified" }, phases);
        Assert.Empty(warnings);
    }
}
