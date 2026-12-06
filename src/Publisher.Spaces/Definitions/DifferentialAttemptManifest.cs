using System.Collections.Immutable;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Persistable, complete intention for a differential INSTALL only. Conserved
// resources are recorded for provenance but never carry new artifacts.
public sealed record DifferentialAttemptManifest : DiscreteSpace<DifferentialAttemptManifest>,
    Transformable<DifferentialAttemptManifest.Input, DifferentialAttemptManifest>
{
    public sealed record Target(CompositionApplication Application, InstallationIdentity Identity,
        DifferentialOperationKind Operation, string RequiredCommit, PublicationAttemptId? PriorAttempt,
        string? PriorCommit, ArtifactManifest? Artifact);

    public readonly record struct Input(VersionedComposition Objective, DeploymentBindingSet Bindings,
        PreparationWorkspace Workspace, ImmutableArray<Target> Targets);

    private DifferentialAttemptManifest(Input input)
    {
        Objective = input.Objective;
        Bindings = input.Bindings;
        Workspace = input.Workspace;
        Targets = LanguageExt.Prelude.Seq<Target>(input.Objective.Topology.StartupOrder.Select(resource =>
            input.Targets.Single(t => t.Application.Resource == resource)).ToArray());
    }

    public VersionedComposition Objective { get; }
    public DeploymentBindingSet Bindings { get; }
    public PreparationWorkspace Workspace { get; }
    public Seq<Target> Targets { get; }
    public Seq<Target> Selected => LanguageExt.Prelude.Seq<Target>(
        Targets.Where(t => t.Operation == DifferentialOperationKind.Install).ToArray());
    public Seq<Target> Conserved => LanguageExt.Prelude.Seq<Target>(
        Targets.Where(t => t.Operation == DifferentialOperationKind.Conserve).ToArray());

    public static Fin<DifferentialAttemptManifest> FromStage(StagedDifferentialPreparation stage)
    {
        if (stage is null) return Error.New("A verified differential stage is required.");
        var candidate = stage.Candidate;
        if (candidate.HasBlocks || !candidate.RequiresChanges ||
            candidate.Decisions.Any(d => d.Operation is not null &&
                d.Operation != DifferentialOperationKind.Conserve &&
                d.Operation != DifferentialOperationKind.Install))
            return Error.New("Differential execution currently accepts only new installations and verified conservation.");

        var selected = stage.Preparation.Applications.ToArray();
        return Transform(new(candidate.Objective, candidate.Bindings, stage.Preparation.Workspace,
            candidate.Decisions.Select(d => new Target(d.Application, d.Identity, d.Operation,
                d.RequiredCommit, d.PriorAttempt, d.PriorCommit,
                selected.SingleOrDefault(a => a.Application == d.Application)?.Manifest)).ToImmutableArray()));
    }

    public static Fin<DifferentialAttemptManifest> Transform(Input input)
    {
        if (input.Objective is null || input.Bindings is null || input.Workspace is null ||
            input.Targets.IsDefaultOrEmpty || input.Targets.Any(t => t is null) ||
            input.Objective != input.Workspace.Composition ||
            input.Objective.Topology != input.Bindings.Topology ||
            input.Targets.Length != input.Objective.Topology.Applications.Count())
            return Error.New("A differential manifest must cover the exact checked-out Composition and binding topology.");

        var required = input.Objective.Topology.Applications.Select(a => a.Resource).ToHashSet();
        var actual = input.Targets.Select(t => t.Application?.Resource).ToArray();
        if (actual.Distinct().Count() != actual.Length || !required.SetEquals(actual) ||
            !input.Targets.Any(t => t.Operation == DifferentialOperationKind.Install))
            return Error.New("Differential execution needs unique complete coverage and at least one new installation.");

        foreach (var target in input.Targets)
        {
            var binding = input.Bindings.Bindings.Single(b => b.Resource == target.Application.Resource);
            var identity = InstallationIdentity.Transform(new(input.Objective, target.Application, binding));
            if (identity.IsFail || !identity.Match(Succ: i => i == target.Identity, Fail: _ => false))
                return Error.New("Differential target installation identity does not match the verified source and binding.");
            var owners = input.Objective.Participants.Where(p =>
                target.Application.Project.Value.StartsWith(p.Source.Path.Value + "/", StringComparison.Ordinal)).ToArray();
            if (owners.Length != 1 || owners[0].Source.Commit.Value != target.RequiredCommit)
                return Error.New("Differential target revision differs from the verified owner pin.");
            if (target.Operation == DifferentialOperationKind.Install)
            {
                if (target.Artifact is null || target.PriorAttempt is not null || target.PriorCommit is not null ||
                    !target.Artifact.Files.Any(f =>
                        f.RelativePath == $"appsettings.{input.Bindings.Environment.Value}.json" && f.Length > 0))
                    return Error.New("A new installation requires an artifact with an environment template and no prior installation.");
            }
            else if (target.Operation == DifferentialOperationKind.Conserve)
            {
                if (target.Artifact is not null || target.PriorAttempt is null ||
                    target.PriorCommit != target.RequiredCommit)
                    return Error.New("A conserved installation requires matching prior provenance and no prepared artifact.");
            }
            else return Error.New("Update, Block or unknown operations are not admitted to this first differential executor.");
        }
        return new DifferentialAttemptManifest(input);
    }
}
