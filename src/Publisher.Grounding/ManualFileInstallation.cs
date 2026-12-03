using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Publications;
using Publisher.Work.Prerequisites.Features;

namespace Publisher.Grounding;

// This adapter owns only file materialization. It has no IIS mutation or HTTP
// capability. The operator must keep the authorized destinations offline.
public sealed class ManualFileInstallation(PreparationWorkspaceRegistry registry, string profileRoot, string journalRoot,
    CancellationToken cancellation = default)
{
    private readonly Dictionary<ApplicationResourceReference, VerifiedArtifactMaterializer> materializers = new();
    private StagedInitialInstallation? accepted;

    public InstallationExecutionAlgebra CreateAlgebra(PublicationJournalAlgebra journal) =>
        new(journal, Revalidate, Copy, _ => Unavailable(), _ => Unavailable(), Recover, Cleanup,
            () => IO.lift(() => cancellation.IsCancellationRequested));

    private static IO<Unit> Unavailable() => IO.lift<Unit>(() =>
        throw new InvalidOperationException("IIS startup and health are not available in manual publication."));

    private IO<Unit> Revalidate(StagedInitialInstallation stage) => IO.lift(() =>
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess || !stage.Plan.IisStatusAbsolved || accepted is not null)
            throw new InvalidOperationException("Explicit manual IIS mode and a fresh x64 Windows execution are required.");
        _ = registry.RequireOwned(stage.Preparation.Workspace);
        var current = new PhysicalDestinationInspector().Observe(stage.Plan.Bindings).Run();
        var artifacts = new DotnetArtifactBuilder(registry).ObserveArtifacts(stage.Preparation).Run();
        _ = FileProfileRegistry.Require(StagedInitialInstallation.Transform(new(stage.Plan, stage.Preparation, current, artifacts)));
        _ = FileProfileRegistry.Require(CheckStagedPrerequisites.Get(new(stage)).Run(new StagedPrerequisiteInspector().CreateAlgebra()));
        foreach (var app in stage.Plan.Applications)
        {
            if (new[] { stage.Preparation.Workspace.Directory.Value, profileRoot, journalRoot }
                .Any(path => VerifiedArtifactMaterializer.Overlaps(path, app.Destination.Value)))
                throw new IOException("Publication destination overlaps Publisher-owned storage.");
            var artifact = stage.Preparation.Applications.Single(a => a.Application == app.Application);
            var materializer = new VerifiedArtifactMaterializer(artifact.Directory.Value, app.Destination.Value, artifact.Manifest);
            materializer.Preflight();
            materializers.Add(app.Application.Resource, materializer);
        }
        accepted = stage;
        return LanguageExt.Prelude.unit;
    });

    private IO<Unit> Copy(PlannedApplication app, PreparedApplication artifact) => IO.lift(() =>
    {
        if (accepted is null || !accepted.Plan.Applications.Any(a => a == app) ||
            !accepted.Preparation.Applications.Any(a => a == artifact && a.Application == app.Application))
            throw new InvalidOperationException("Copy is not part of this accepted stage.");
        materializers[app.Application.Resource].Copy();
        return LanguageExt.Prelude.unit;
    });

    private IO<Unit> Recover(StagedInitialInstallation stage) => IO.lift(() =>
    {
        // Only reachable before any copy intent. No automatic file deletion
        // after copy when IIS state cannot be verified.
        if (accepted != stage) throw new InvalidOperationException("Unknown manual attempt.");
        foreach (var app in stage.Plan.Applications)
        {
            VerifiedArtifactMaterializer.RequireUnlinkedDirectory(app.Destination.Value);
            if (Directory.EnumerateFileSystemEntries(app.Destination.Value).Any())
                throw new IOException("Manual destination is no longer empty.");
        }
        return LanguageExt.Prelude.unit;
    });

    private IO<Unit> Cleanup(PreparationWorkspace workspace) => IO.lift(() =>
    {
        if (accepted?.Preparation.Workspace != workspace)
            throw new InvalidOperationException("Unknown preparation workspace.");
        foreach (var materializer in materializers.Values) materializer.VerifyInstalled();
        registry.DeleteOwnedWorkspace(workspace);
        if (Directory.Exists(workspace.Directory.Value)) throw new IOException("Workspace cleanup was not verified.");
        return LanguageExt.Prelude.unit;
    });
}
