namespace Publisher.Grounding;

internal static class StandaloneFailure
{
    internal static PublisherOperatorException FromAttempt(Exception failure, Guid id,
        string phase, string? target, bool provisioning, bool verifiedTarget,
        string journalPath, Func<PreparationCommandDiagnostic, string> recordDiagnostic,
        Action recordIntervention)
    {
        if (verifiedTarget)
            return new($"Attempt {id:D}: target was verified and origin journal succeeded, but mandatory ledger write failed. Reconcile the record; do not reinstall. Journal: {journalPath}.",
                "APP27", OperatorFailureDisposition.RecordIncomplete);
        var build = Find<PreparationCommandFailedException>(failure);
        var curated = Find<PublisherOperatorException>(failure);
        var cancelled = Find<OperationCanceledException>(failure) is not null;
        string diagnostic = "";
        if (build is not null)
        {
            try { diagnostic = " Diagnostic: " + recordDiagnostic(build.Diagnostic); }
            catch { diagnostic = " Diagnostic persistence failed; use the details shown here."; }
        }
        string journalStatus;
        try { recordIntervention(); journalStatus = " Journal: " + journalPath; }
        catch { journalStatus = " Journal update failed; last recorded phase: " + phase + ". Journal: " + journalPath; }
        var code = build is not null ? BuildCode(build.Diagnostic) : curated?.Code ??
            (cancelled ? "APP17" : phase switch
            {
                "PreparationStarted" => "APP07",
                "ArtifactRestoreStarted" => "APP08",
                "ArtifactBuildStarted" => "APP09",
                "ArtifactPublishStarted" => "APP10",
                "ProvisioningStarted" => "APP12",
                "CopyStarted" => "APP14",
                "ConfigurationHandoffStarted" or "ConfigurationArtifactVerificationStarted" or "ConfigurationWebConfigVerificationStarted" => "APP18",
                "StartRequested" => "APP19",
                "AutoStartFinalizationStarted" or "AutoStartFinalized" => "APP23",
                "ManifestWriting" => "APP25",
                "WorkspaceCleanupStarted" => "APP28",
                _ => "ExecutionFailed"
            });
        var disposition = cancelled ? OperatorFailureDisposition.Cancelled :
            provisioning ? OperatorFailureDisposition.EffectsUncertain :
            curated?.Disposition == OperatorFailureDisposition.Rejected ? OperatorFailureDisposition.Rejected :
            OperatorFailureDisposition.FailedWithoutProvisioning;
        var detail = build?.Message ?? curated?.Message ??
            (cancelled ? "Owner did not confirm continuation." : "Failure category: " + failure.GetType().Name + ".");
        return new($"Attempt {id:D}; phase: {phase}" + (target is null ? "" : "; participant: " + target) +
            ". " + detail + diagnostic + journalStatus +
            (provisioning ? " Publisher provisioning was requested; effects require inspection before retry." :
                " No Publisher IIS provisioning was requested; reobserve targets before retry."),
            code, disposition);
    }

    internal static string BuildCode(PreparationCommandDiagnostic d) => d.Failure switch
    {
        "ProcessStartFailed" => "BLD12",
        "ProcessTimeout" => "BLD11",
        "CSharpFailure" => "BLD06",
        "MSBuildFailure" => "BLD07",
        "FrontendFailure" => d.Codes.Any(x => x.StartsWith("TS", StringComparison.Ordinal)) ? "BLD09" : "BLD08",
        "NuGetFailure" when d.Codes.Contains("NU1101") || d.Codes.Contains("NU1102") => "BLD03",
        "NuGetFailure" when d.Codes.Contains("NU1605") => "BLD04",
        "NuGetFailure" when d.Codes.Contains("NU1301") => "BLD02",
        "PublishFailed" => "BLD10",
        _ => "BLD18"
    };

    internal static T? Find<T>(Exception failure) where T : Exception
    {
        for (Exception? e = failure; e is not null; e = e.InnerException)
            if (e is T found) return found;
        return null;
    }
}
