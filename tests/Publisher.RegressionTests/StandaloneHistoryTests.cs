using System.Text.Json;
using Publisher.Grounding;
using Publisher.Hosting;

namespace Publisher.RegressionTests;

public sealed class StandaloneHistoryTests
{
    [Fact]
    public void Empty_history_does_not_create_publisher_directory()
    {
        var root = Directory.CreateTempSubdirectory("publisher-history-");
        try
        {
            Assert.Empty(StandaloneHistory.List(root.FullName));
            Assert.Null(StandaloneHistory.State(root.FullName).Head);
            Assert.Equal("REC02", Assert.Throws<PublisherOperatorException>(() =>
                StandaloneHistory.Find(root.FullName, Guid.NewGuid())).Code);
            Assert.False(Directory.Exists(Path.Combine(root.FullName, ".publisher")));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void Failed_attempt_is_a_successful_historical_query_without_new_effects()
    {
        var root = Directory.CreateTempSubdirectory("publisher-history-");
        try
        {
            var owner = Path.Combine(root.FullName, ".publisher");
            var attempts = Path.Combine(owner, "attempts");
            PrivateJournalDirectory.Ensure(owner, true);
            PrivateJournalDirectory.Ensure(attempts, true);
            File.WriteAllBytes(Path.Combine(attempts, ".apply.lock"), []);
            var id = Guid.NewGuid();
            var file = Path.Combine(attempts, "attempt-" + id.ToString("N") + ".json");
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                schemaVersion = 1, attempt = id.ToString("N"), root = root.FullName,
                targets = new[] { new { site = "fixture" } },
                events = new[]
                {
                    new { phase = "Opened", at = "2026-12-09T03:00:00Z" },
                    new { phase = "PreparationStarted", at = "2026-12-09T03:01:00Z" },
                    new { phase = "InterventionRequired", at = "2026-12-09T03:02:00Z" }
                }
            });
            File.WriteAllBytes(file, bytes);
            var result = StandaloneHistory.Find(root.FullName, id);
            Assert.Equal("InterventionRequired", result.Events[^1].Phase);
            Assert.True(result.PreparationOnly);
            Assert.Null(result.DiagnosticFile);
            Assert.Single(StandaloneHistory.List(root.FullName));
            Assert.Equal(bytes, File.ReadAllBytes(file));
            if (OperatingSystem.IsWindows())
            {
                using var output = new StringWriter();
                using var error = new StringWriter();
                using var input = new StringReader("untouched");
                Assert.Equal(0, CommandLine.Run(["attempt", "status", id.ToString("D"), "--root", root.FullName],
                    output, error, input: input));
                Assert.Contains("InterventionRequired", output.ToString());
                Assert.Equal("untouched", input.ReadLine());
            }
            File.WriteAllText(file, "{}");
            Assert.Equal("HIS01", Assert.Throws<PublisherOperatorException>(() =>
                StandaloneHistory.List(root.FullName)).Code);
        }
        finally { root.Delete(true); }
    }
}
