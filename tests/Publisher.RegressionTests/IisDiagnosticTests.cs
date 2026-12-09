using Publisher.Grounding;

namespace Publisher.RegressionTests;

public sealed class IisDiagnosticTests
{
    [Fact]
    public void Provisioning_substage_is_preserved_without_arbitrary_powershell_output()
    {
        var failure = StandalonePowerShell.DescribeFailure("Publisher.Grounding.ProvisionStandaloneIis.ps1",
            "Provisioning failed.", 1, "Standalone IIS provisioning failed at ACL identity resolution\r\npassword=private\r\n");
        Assert.Equal("APP12", failure.Code);
        Assert.Contains("ACL identity resolution", failure.Message);
        Assert.Contains("exit: 1", failure.Message);
        Assert.DoesNotContain("private", failure.Message);
    }

    [Fact]
    public void Unrecognized_substage_is_not_echoed()
    {
        var failure = StandalonePowerShell.DescribeFailure("Publisher.Grounding.FinalizeStandaloneIis.ps1",
            "Finalization failed.", 1, "Standalone IIS startup finalization failed at private-token");
        Assert.Equal("APP23", failure.Code);
        Assert.Contains("substage not established", failure.Message);
        Assert.DoesNotContain("private-token", failure.Message);
    }
}
