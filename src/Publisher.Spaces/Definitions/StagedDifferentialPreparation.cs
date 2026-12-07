using System.Collections.Immutable;
using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Preflight only. A stage cannot authorize deployment, restart, config changes,
// SQL migrations or reuse without a later fresh admission and revalidation.
public sealed record StagedDifferentialPreparation : DiscreteSpace<StagedDifferentialPreparation>,
    Transformable<StagedDifferentialPreparation.Input, StagedDifferentialPreparation>
{
    public readonly record struct Input(PreparedDifferentialComposition Preparation,
        DifferentialPublicationCandidate Reobserved, IisEnvironmentObservation CurrentIis,
        ImmutableArray<ArtifactObservation> CurrentArtifacts);

    private StagedDifferentialPreparation(PreparedDifferentialComposition preparation)
        => Preparation = preparation;

    public PreparedDifferentialComposition Preparation { get; }
    public DifferentialPublicationCandidate Candidate => Preparation.Scope.Candidate;

    public static Fin<StagedDifferentialPreparation> Transform(Input input)
    {
        if (input.Preparation is null || input.Reobserved is null || input.CurrentIis is null ||
            input.CurrentArtifacts.IsDefault ||
            input.Reobserved != input.Preparation.Scope.Candidate)
            return Error.New("Differential installations, source requirements or recorded history changed during preparation.");

        var prepared = input.Preparation.Applications.ToArray();
        if (input.CurrentArtifacts.Length != prepared.Length ||
            input.CurrentArtifacts.Select(a => a?.Resource).Distinct(StringComparer.Ordinal).Count() != prepared.Length ||
            input.CurrentArtifacts.Any(a => a is null))
            return Error.New("Staged differential artifact evidence must exactly cover the selected applications.");

        foreach (var artifact in prepared)
        {
            var observed = input.CurrentArtifacts.SingleOrDefault(a =>
                a.Resource == artifact.Application.Resource.Value);
            if (observed is null ||
                !PreparedApplication.Transform(new(input.Preparation.Workspace, artifact.Application,
                    artifact.Environment, observed))
                    .Match(Succ: value => value == artifact, Fail: _ => false))
                return Error.New("Selected prepared artifact differs from its recorded manifest.");
        }

        // Volume capacity is checked only for installations that would change,
        // not for the retained four applications. This is a lower bound.
        foreach (var volume in prepared.GroupBy(a =>
            input.Reobserved.Bindings.Bindings.Single(b => b.Resource == a.Application.Resource)
                .Destination.Value[..2], StringComparer.OrdinalIgnoreCase))
        {
            decimal required = 0;
            long available = long.MaxValue;
            foreach (var artifact in volume)
            {
                foreach (var file in artifact.Manifest.Files)
                    required += file.Length;
                var target = input.CurrentIis.Targets.SingleOrDefault(t =>
                    t.Resource == artifact.Application.Resource.Value);
                if (target is null || target.FreeBytes <= 0)
                    return Error.New("Current IIS capacity evidence for a selected application is missing.");
                available = Math.Min(available, target.FreeBytes);
            }
            if (required > available)
                return Error.New("Insufficient observed capacity for the differential artifacts on volume " + volume.Key);
        }
        return new StagedDifferentialPreparation(input.Preparation);
    }
}
