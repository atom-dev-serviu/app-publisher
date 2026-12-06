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
    public void Init_requires_explicit_root_and_port_without_touching_IIS()
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        Assert.Equal(2, CommandLine.Run(
            ["init", "atom-dev-serviu/api-gateway-segurity", "v1.0.0.0-preview.1"],
            output, errors));
        Assert.Contains("--root", errors.ToString());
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
