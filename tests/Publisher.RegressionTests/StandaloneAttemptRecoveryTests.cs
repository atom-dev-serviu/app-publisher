using System.Text.Json;
using Publisher.Grounding;

namespace Publisher.RegressionTests;

public sealed class StandaloneAttemptRecoveryTests
{
    private static JsonDocument History(params (string Phase, string? Target)[] events) =>
        JsonDocument.Parse("[" + string.Join(",", events.Select(e =>
            "{\"at\":\"2026-12-08T12:00:00Z\",\"phase\":\"" + e.Phase + "\"" +
            (e.Target is null ? "" : ",\"target\":\"" + e.Target + "\"") + "}")) + "]");

    private static HashSet<string> Names() => new(StringComparer.OrdinalIgnoreCase) { "new", "old" };

    [Fact]
    public void Build_failure_can_be_closed_but_only_for_the_identified_prepared_target()
    {
        using var data = History(("Opened", null), ("PreparationStarted", null),
            ("PinnedSourceAcquired", null), ("ArtifactRestoreStarted", "new"),
            ("ArtifactBuildStarted", "new"), ("InterventionRequired", null));
        var started = StandaloneAttemptRecovery.RequirePreProvisioning(data.RootElement.EnumerateArray().ToArray(), Names());
        Assert.Equal("new", Assert.Single(started));
    }

    [Fact]
    public void Abrupt_interruption_before_provisioning_is_distinct_from_success()
    {
        using var data = History(("Opened", null), ("PreparationStarted", null));
        Assert.Empty(StandaloneAttemptRecovery.RequirePreProvisioning(data.RootElement.EnumerateArray().ToArray(), Names()));
    }

    [Theory]
    [InlineData("ProvisioningStarted")]
    [InlineData("CopyStarted")]
    [InlineData("Succeeded")]
    [InlineData("UnexpectedPhase")]
    [InlineData("ClosedWithoutInstallation")]
    public void Uncertain_or_terminal_history_cannot_be_recovered_as_pre_provisioning(string phase)
    {
        using var data = History(("Opened", null), ("PreparationStarted", null), (phase, null),
            ("InterventionRequired", null));
        Assert.Throws<IOException>(() => StandaloneAttemptRecovery.RequirePreProvisioning(
            data.RootElement.EnumerateArray().ToArray(), Names()));
    }

    [Fact]
    public void Unrecognized_target_and_out_of_order_events_are_rejected()
    {
        using var unknown = History(("Opened", null), ("PreparationStarted", null),
            ("PinnedSourceAcquired", null), ("ArtifactRestoreStarted", "foreign"));
        Assert.Throws<IOException>(() => StandaloneAttemptRecovery.RequirePreProvisioning(
            unknown.RootElement.EnumerateArray().ToArray(), Names()));
        using var outOfOrder = History(("Opened", null), ("PreparationStarted", null),
            ("PinnedSourceAcquired", null), ("ArtifactBuildStarted", "new"));
        Assert.Throws<IOException>(() => StandaloneAttemptRecovery.RequirePreProvisioning(
            outOfOrder.RootElement.EnumerateArray().ToArray(), Names()));
    }
}
