using System.Text.Json;
using Publisher.Grounding;

namespace Publisher.RegressionTests;

public sealed class ScopedStandaloneAdmissionTests
{
    private const string Root = @"C:\Serviu";
    private static readonly Guid Id = Guid.Parse("12345678-1234-1234-1234-123456789abc");
    private static string File => "attempt-" + Id.ToString("N") + ".json";
    private static StandaloneResourceScope Other => new("other", "other", Root + "\\other", 45101);

    private static JsonDocument History(bool scope = true, string tail = "InterventionRequired")
    {
        var events = new (string Phase, string? Target)[]
        {
            ("Opened", null), ("PreparationStarted", null), ("PinnedSourceAcquired", null),
            ("ArtifactRestoreStarted", "old"), ("ArtifactBuildStarted", "old"),
            ("ArtifactPublishStarted", "old"), ("ArtifactPrepared", "old"), ("Prepared", null),
            ("ProvisioningStarted", null), ("Provisioned", null), ("CopyStarted", "old"), (tail, null)
        };
        return JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            schemaVersion = 1, attempt = Id.ToString("N"), root = Root,
            targets = new[] { scope
                ? new Dictionary<string, object> { ["site"] = "old", ["directory"] = Root + "\\old", ["pool"] = "old", ["port"] = 45100 }
                : new Dictionary<string, object> { ["site"] = "old", ["directory"] = Root + "\\old" } },
            events = events.Select(e =>
            {
                var item = new Dictionary<string, object> { ["phase"] = e.Phase, ["at"] = "2026-12-09T03:00:00Z" };
                if (e.Target is not null) item["target"] = e.Target;
                return item;
            })
        }));
    }

    [Fact]
    public void Recognized_pre_handoff_effects_can_be_disjoint()
    {
        using var history = History();
        Assert.True(StandaloneAdmission.IsDisjointBeforeHandoff(history.RootElement, File, Root, [Other]));
        Assert.False(StandaloneAdmission.IsDisjointBeforeHandoff(history.RootElement, File, Root, [Other with { Port = 45100 }]));
        Assert.False(StandaloneAdmission.IsDisjointBeforeHandoff(history.RootElement, File, Root, [Other with { Pool = "old" }]));
        Assert.False(StandaloneAdmission.IsDisjointBeforeHandoff(history.RootElement, File, Root, [Other with { Directory = Root + "\\old\\child" }]));
        Assert.False(StandaloneAdmission.IsDisjointBeforeHandoff(history.RootElement, File, Root, [Other with { Site = "old" }]));
    }

    [Theory]
    [InlineData(false, "InterventionRequired")]
    [InlineData(true, "StartRequested")]
    [InlineData(true, "ConfigurationHandoffStarted")]
    [InlineData(true, "Unknown")]
    public void Unknown_or_later_effects_do_not_establish_independence(bool scope, string tail)
    {
        using var history = History(scope, tail);
        Assert.False(StandaloneAdmission.IsDisjointBeforeHandoff(history.RootElement, File, Root, [Other]));
    }
}
