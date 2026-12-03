using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record PreparationWorkspace : DiscreteSpace<PreparationWorkspace>, Transformable<PreparationWorkspace.Input, PreparationWorkspace>
{
    public readonly record struct Input(ResolvedPublicationTag Version, SourceWorkspaceObservation Observation);
    private PreparationWorkspace(PreparationWorkspaceId id, LocalSourceDirectory directory, VersionedComposition composition)
    {
        Id = id;
        Directory = directory;
        Composition = composition;
    }
    public PreparationWorkspaceId Id { get; }
    public LocalSourceDirectory Directory { get; }
    public VersionedComposition Composition { get; }

    public static Fin<PreparationWorkspace> Transform(Input input)
    {
        if (input.Version is null || input.Observation is null) return Error.New("Preparation requires an observed owned workspace.");
        return from id in PreparationWorkspaceId.Transform(new(input.Observation.Id))
               from directory in LocalSourceDirectory.Transform(new(input.Observation.Directory))
               from source in VersionedComposition.Transform(new(input.Version, input.Observation.Source))
               select new PreparationWorkspace(id, directory, source);
    }
}
