using System.Collections.Immutable;
using Publisher.Hosting;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Xunit;

namespace Publisher.RegressionTests;

public sealed class SingleServiceInitTests
{
    [Fact]
    public void Single_service_plan_keeps_the_owner_identity_and_incremented_loopback_port()
    {
        var plan = SingleServiceInitPlan.Transform(new(
            Version("atom-dev-serviu/api-gateway-segurity"),
            Require(WindowsInstallDirectory.Transform(new(@"C:\inetpub\Serviu"))),
            Require(LaboratoryPort.Transform(new(45100))), 45105));
        var candidate = Require(plan);
        Assert.Equal("api-gateway-segurity", candidate.Name);
        Assert.Equal(@"C:\inetpub\Serviu\api-gateway-segurity", candidate.Destination);
        Assert.Equal("http://127.0.0.1:45105/", candidate.Address);
        Assert.Equal("http://127.0.0.1:45105/healthz", candidate.HealthAddress);
    }

    [Theory]
    [InlineData(45099)]
    [InlineData(0)]
    [InlineData(65536)]
    public void Rejects_ports_outside_the_incremental_range(int port)
    {
        var result = SingleServiceInitPlan.Transform(new(
            Version("atom-dev-serviu/api-gateway-segurity"),
            Require(WindowsInstallDirectory.Transform(new(@"C:\inetpub\Serviu"))),
            Require(LaboratoryPort.Transform(new(45100))), port));
        Assert.True(result.IsFail);
    }

    [Fact]
    public void Rejects_repository_names_unsafe_for_IIS()
    {
        var result = SingleServiceInitPlan.Transform(new(
            Version("atom-dev-serviu/invalid_service_name"),
            Require(WindowsInstallDirectory.Transform(new(@"C:\inetpub\Serviu"))),
            Require(LaboratoryPort.Transform(new(45100))), 45105));
        Assert.True(result.IsFail);
    }

    [Fact]
    public void Init_requires_port_from_cli_or_configuration_without_touching_IIS()
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        Assert.Equal(2, CommandLine.Run(
            ["init", "v1.0.0.0-preview.1", "--root", @"C:\publisher-nonexistent-fixture"],
            output, errors));
        Assert.Contains("--first-port", errors.ToString());
    }

    [Fact]
    public void Init_rejects_repository_and_ambient_credential_arguments_before_reading_tokens()
    {
        foreach (var args in new[]
        {
            new[] { "init", "atom-dev-serviu/api-gateway-security", "v1.0.0.0-preview.1",
                "--root", @"C:\inetpub\Serviu", "--first-port", "45100" },
            new[] { "init", "v1.0.0.0-preview.1", "--root", @"C:\inetpub\Serviu",
                "--first-port", "45100", "--github-gcm" },
            new[] { "init", "v1.0.0.0-preview.1", "--root", @"C:\inetpub\Serviu",
                "--first-port", "45100", "--github-token-stdin" }
        })
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            using var input = new StringReader("unconsumed-token");
            Assert.Equal(2, CommandLine.Run(args, output, error, input: input));
            Assert.Equal("unconsumed-token", input.ReadLine());
        }
    }

    [Fact]
    public void Init_apply_requests_distinct_repository_and_package_credentials()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var input = new StringReader("synthetic-fine-grained\\nfixture-user\\n");
        Assert.Equal(2, CommandLine.Run(["init", "v1.0.0.0-preview.1",
            "--root", @"C:\inetpub\Serviu", "--first-port", "45100", "--apply"],
            output, error, input: input));
        Assert.Contains("Missing or invalid explicit GitHub Packages", error.ToString());
        Assert.DoesNotContain("synthetic-fine-grained", output.ToString() + error.ToString());
    }

    [Theory]
    [InlineData("Git tag discovery", true, "Git tag discovery")]
    [InlineData("tag resolution", true, "tag resolution")]
    [InlineData("IIS preflight", true, "IIS preflight")]
    [InlineData("IIS PowerShell inspection", true, "IIS PowerShell inspection")]
    [InlineData("IIS port parse", true, "IIS port parse")]
    [InlineData("IIS semantic plan validation", true, "IIS semantic plan validation")]
    public void Preview_reports_failure_phase_without_exposing_exception_contents(
        string phase, bool useGcm, string expectedPhase)
    {
        var failure = new InvalidOperationException("PRIVATE_CREDENTIAL_DO_NOT_PRINT");
        var message = ServiceInitCommandLine.DescribePreviewFailure(phase, failure, useGcm);
        Assert.Contains(expectedPhase, message, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE_CREDENTIAL_DO_NOT_PRINT", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Git ls-remote failed (exit 128). No usable cached GitHub credential in Git Credential Manager (interactive login is disabled).", "no cached credential")]
    [InlineData("Git ls-remote failed (exit 128). Git Credential Manager is not installed or available on PATH.", "Git Credential Manager is unavailable")]
    [InlineData("Git ls-remote failed (exit 128). GitHub requires authentication. Use --github-gcm or --github-token-stdin.", "explicit fine-grained PAT was rejected or unavailable")]
    public void Git_source_failures_have_sanitized_actionable_messages(string cause, string expected)
    {
        var message = ServiceInitCommandLine.DescribePreviewFailure(
            "Git tag discovery", new InvalidOperationException(cause), true);
        Assert.Contains(expected, message, StringComparison.Ordinal);
        Assert.DoesNotContain("exit 128", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Init_IIS_payloads_serialize_with_generated_metadata_without_reflection()
    {
        var selected = System.Text.Json.JsonSerializer.Serialize(
            new Publisher.Grounding.SingleServicePortSelectionInput(
                @"C:\inetpub\Serviu", "api-gateway-security", 45100),
            Publisher.Grounding.PublisherIisJson.Default.SingleServicePortSelectionInput);
        using var selectedDoc = System.Text.Json.JsonDocument.Parse(selected);
        Assert.Equal(45100, selectedDoc.RootElement.GetProperty("FirstPort").GetInt32());

        var provisioning = System.Text.Json.JsonSerializer.Serialize(
            new Publisher.Grounding.SingleServiceProvisionInput(@"C:\inetpub\Serviu", null,
                [new Publisher.Grounding.SingleServiceProvisionSite(
                    "api-gateway-security", "api-gateway-security",
                    @"C:\inetpub\Serviu\api-gateway-security", 45105)]),
            Publisher.Grounding.PublisherIisJson.Default.SingleServiceProvisionInput);
        using var provisionDoc = System.Text.Json.JsonDocument.Parse(provisioning);
        Assert.Equal("api-gateway-security",
            provisionDoc.RootElement.GetProperty("Sites")[0].GetProperty("Name").GetString());

        var finalization = System.Text.Json.JsonSerializer.Serialize(
            new Publisher.Grounding.SingleServiceFinalizeInput(@"C:\inetpub\Serviu",
                [new Publisher.Grounding.SingleServiceFinalizeTarget(
                    "api-gateway-security", @"C:\inetpub\Serviu\api-gateway-security",
                    45105, "http", null)]),
            Publisher.Grounding.PublisherIisJson.Default.SingleServiceFinalizeInput);
        using var finalDoc = System.Text.Json.JsonDocument.Parse(finalization);
        Assert.Equal("http", finalDoc.RootElement.GetProperty("Targets")[0].GetProperty("Scheme").GetString());
    }

    [Theory]
    [InlineData("atom-dev-serviu/api-gateway-security", true)]
    [InlineData("atom-dev-serviu/api-gateway-segurity", true)]
    [InlineData("atom-dev-serviu/other-service", false)]
    public void Gateway_uses_the_renamed_repository_identity(string repository, bool gateway)
    {
        Assert.Equal(gateway,
            Publisher.Grounding.SingleServiceInitialization.IsGateway(Version(repository)));
    }

    [Theory]
    [InlineData("atom-dev-serviu/api-gateway-security")]
    [InlineData("atom-dev-serviu/api-gateway-segurity")]
    public void Gateway_template_includes_passthrough_and_survives_exact_copy_validation(string repository)
    {
        var directory = Path.Combine(Path.GetTempPath(), "app-publisher-gateway-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var webConfig = Path.Combine(directory, "web.config");
            File.WriteAllText(webConfig,
                """<configuration><system.webServer><aspNetCore processPath="dotnet" arguments=".\Gateway.dll" /></system.webServer></configuration>""");
            var plan = Require(SingleServiceInitPlan.Transform(new(
                Version(repository),
                Require(WindowsInstallDirectory.Transform(new(@"C:\inetpub\Serviu"))),
                Require(LaboratoryPort.Transform(new(45100))), 45105)));
            var baseline = Publisher.Grounding.SingleServiceInitialization.PrepareOperationalTemplate(plan, directory);
            Assert.Equal(File.ReadAllText(webConfig), baseline);
            Assert.Contains("GATEWAY_ACCESS_MODE", baseline, StringComparison.Ordinal);
            Assert.Contains("passthrough", baseline, StringComparison.Ordinal);
            Publisher.Grounding.SingleServiceInitialization.VerifyConfiguredWebConfig(baseline, webConfig, plan);
            File.WriteAllText(webConfig, baseline.Replace("passthrough", "daily-code"));
            Assert.Throws<InvalidDataException>(() =>
                Publisher.Grounding.SingleServiceInitialization.VerifyConfiguredWebConfig(baseline, webConfig, plan));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static ResolvedPublicationTag Version(string repository)
    {
        var tag = Require(PublicationTag.Transform(new("v1.0.0.0-preview.1")));
        return Require(ResolvedPublicationTag.Transform(new(
            Require(RepositoryReference.Transform(new(repository))),
            tag, ImmutableArray.Create(new RemoteTagObservation(
                tag.Value, new string('a', 40), null)))));
    }

    private static T Require<T>(LanguageExt.Fin<T> result) =>
        result.Match(Succ: x => x, Fail: e => throw new InvalidOperationException(e.ToString()));
}
