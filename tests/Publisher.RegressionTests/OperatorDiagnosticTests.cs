using Publisher.Grounding;
using Publisher.Hosting;

namespace Publisher.RegressionTests;

public sealed class OperatorDiagnosticTests
{
    [Fact]
    public void Known_error_retains_location_and_member_without_raw_output()
    {
        var root = Directory.CreateTempSubdirectory("publisher-error-");
        try
        {
            var file = Path.Combine(root.FullName, "Program.cs");
            File.WriteAllText(file, "builder.Services.AddSrvDialogs();\n");
            var collector = new SafeBuildErrorCollector(root.FullName);
            collector.Observe($"{file}(1,18): error CS1061: 'IServiceCollection' does not contain a defi");
            collector.Observe("nition for 'AddSrvDialogs' github_pat_MUST_NOT_LEAK\n");
            collector.Observe($"{file}(1,1): error CS1029: arbitrary #error password=hidden\n");
            var results = collector.Details;
            Assert.Equal(2, results.Length);
            Assert.Equal("Program.cs", results[0].File);
            Assert.Equal(1, results[0].Line);
            Assert.Contains("AddSrvDialogs", results[0].Description);
            Assert.DoesNotContain("MUST_NOT_LEAK", string.Join(" ", results.Select(x => x.Description)));
            Assert.DoesNotContain("hidden", results[1].Description);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void Overlong_and_arbitrary_output_is_not_retained()
    {
        var collector = new SafeBuildErrorCollector(null);
        collector.Observe("arbitrary token=secret\n");
        collector.Observe(new string('x', 9000) + " error CS1061: private\n");
        collector.CompleteLine();
        Assert.Empty(collector.Details);
    }

    [Theory]
    [InlineData(OperatorFailureDisposition.Rejected, 3)]
    [InlineData(OperatorFailureDisposition.FailedWithoutProvisioning, 4)]
    [InlineData(OperatorFailureDisposition.EffectsUncertain, 7)]
    [InlineData(OperatorFailureDisposition.Cancelled, 6)]
    [InlineData(OperatorFailureDisposition.RecordIncomplete, 8)]
    public void Dispositions_have_distinct_exits(OperatorFailureDisposition disposition, int exit)
    {
        using var writer = new StringWriter();
        Assert.Equal(exit, OperatorFailurePresentation.Write(writer,
            new PublisherOperatorException("Safe fixture", "APP04", disposition)));
        Assert.Contains("APP04", writer.ToString());
    }

    [Fact]
    public void Journal_write_failure_preserves_original_diagnostic()
    {
        var failure = new PreparationCommandFailedException(new("build", "fixture", "Project.csproj",
            1, 120, "CSharpFailure", ["CS1061"]));
        var result = StandaloneFailure.FromAttempt(failure, Guid.NewGuid(), "ArtifactBuildStarted",
            "fixture", false, false, "journal.json", _ => throw new IOException("sensitive"),
            () => throw new IOException("sensitive"));
        Assert.Equal("BLD06", result.Code);
        Assert.Equal(OperatorFailureDisposition.FailedWithoutProvisioning, result.Disposition);
        Assert.Contains("Diagnostic persistence failed", result.Message);
        Assert.Contains("Journal update failed", result.Message);
        Assert.Contains("CS1061", result.Message);
        Assert.DoesNotContain("sensitive", result.Message);
    }
}
