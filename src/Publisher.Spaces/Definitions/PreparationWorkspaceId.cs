using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record PreparationWorkspaceId : DiscreteSpace<PreparationWorkspaceId>, Transformable<PreparationWorkspaceId.Input, PreparationWorkspaceId>
{
    public readonly record struct Input(Guid Value);
    private PreparationWorkspaceId(Guid value) => Value = value;
    public Guid Value { get; }
    public static Fin<PreparationWorkspaceId> Transform(Input input) => new PreparationWorkspaceId(input.Value);
}
