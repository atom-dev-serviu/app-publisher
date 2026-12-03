using System.Collections.Immutable;
using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Preflight evidence only. External configuration, SQL, runtime, permission
// and operator authorization still have to be established before installation.
public sealed record StagedInitialInstallation : DiscreteSpace<StagedInitialInstallation>,
    Transformable<StagedInitialInstallation.Input, StagedInitialInstallation>
{
    public readonly record struct Input(InitialInstallationCandidate Plan, PreparedComposition Preparation,
        IisEnvironmentObservation CurrentTargets, ImmutableArray<ArtifactObservation> CurrentArtifacts);
    private StagedInitialInstallation(InitialInstallationCandidate plan, PreparedComposition preparation)
    {
        Plan = plan;
        Preparation = preparation;
    }
    public InitialInstallationCandidate Plan { get; }
    public PreparedComposition Preparation { get; }

    public static Fin<StagedInitialInstallation> Transform(Input input)
    {
        if (input.Plan is null || input.Preparation is null ||
            input.Plan.Composition != input.Preparation.Workspace.Composition ||
            input.Plan.Bindings.Environment != input.Preparation.Environment)
            return Error.New("Prepared source or environment differs from the plan.");
        if (input.CurrentTargets is null || input.CurrentArtifacts.IsDefault)
            return Error.New("Current target and artifact evidence is required.");

        var current = InitialInstallationCandidate.Transform(new(input.Plan.Composition, input.Plan.Bindings, input.CurrentTargets, input.Plan.IisStatusAbsolved));
        return current.Match(Succ: observed =>
        {
            if (observed != input.Plan) return Fin.Fail<StagedInitialInstallation>(Error.New("Authorized targets or IIS verification mode changed after planning."));
            if (input.CurrentArtifacts.Length != input.Preparation.Applications.Count() ||
                input.CurrentArtifacts.Select(a => a.Resource).Distinct(StringComparer.Ordinal).Count() != input.CurrentArtifacts.Length)
                return Fin.Fail<StagedInitialInstallation>(Error.New("Current artifact evidence does not cover the entire preparation."));
            foreach (var prepared in input.Preparation.Applications)
            {
                var evidence = input.CurrentArtifacts.SingleOrDefault(a => a.Resource == prepared.Application.Resource.Value);
                if (evidence is null)
                    return Fin.Fail<StagedInitialInstallation>(Error.New("Missing current artifact evidence."));
                if (!PreparedApplication.Transform(new(input.Preparation.Workspace, prepared.Application, prepared.Environment, evidence))
                    .Match(Succ: a => a == prepared, Fail: _ => false))
                    return Fin.Fail<StagedInitialInstallation>(Error.New("Prepared artifact changed: " + prepared.Application.Resource.Value));
            }

            // A single volume must hold the sum, not merely each individual artifact.
            // Report a lower bound only; actual capacity can change and overhead exists.
            foreach (var volume in input.Plan.Applications.GroupBy(a => a.Destination.Value[..2], StringComparer.OrdinalIgnoreCase))
            {
                decimal required = 0;
                long available = long.MaxValue;
                foreach (var application in volume)
                {
                    var prepared = input.Preparation.Applications.Single(a => a.Application.Resource == application.Application.Resource);
                    foreach (var file in prepared.Manifest.Files) required += file.Length;
                    var freeBytes = input.Plan.IisStatusAbsolved
                        ? input.CurrentTargets.ManualDestinations.Single(t => t.Resource == application.Application.Resource.Value).FreeBytes
                        : input.CurrentTargets.Targets.Single(t => t.Resource == application.Application.Resource.Value).FreeBytes;
                    available = Math.Min(available, freeBytes);
                }
                if (required > available)
                    return Fin.Fail<StagedInitialInstallation>(Error.New("Insufficient observed aggregate artifact capacity on volume " + volume.Key));
            }
            return Fin.Succ(new StagedInitialInstallation(input.Plan, input.Preparation));
        }, Fail: e => Fin.Fail<StagedInitialInstallation>(e));
    }
}
