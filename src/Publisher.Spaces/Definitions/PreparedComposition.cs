using System.Collections.Immutable;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record PreparedComposition : DiscreteSpace<PreparedComposition>, Transformable<PreparedComposition.Input, PreparedComposition>
{
    public readonly record struct Input(PreparationWorkspace Workspace, DeploymentEnvironment Environment,
        ImmutableArray<PreparedApplication> Applications);
    private PreparedComposition(Input input)
    {
        Workspace = input.Workspace;
        Environment = input.Environment;
        Applications = LanguageExt.Prelude.Seq<PreparedApplication>(input.Workspace.Composition.Topology.StartupOrder
            .Select(r => input.Applications.Single(a => a.Application.Resource == r)).ToArray());
    }
    public PreparationWorkspace Workspace { get; }
    public DeploymentEnvironment Environment { get; }
    public Seq<PreparedApplication> Applications { get; }

    public static Fin<PreparedComposition> Transform(Input input)
    {
        if (input.Workspace is null || input.Environment is null || input.Applications.IsDefault ||
            input.Applications.Any(a => a is null || a.WorkspaceId != input.Workspace.Id || a.Environment != input.Environment))
            return Error.New("Prepared applications do not belong to the same workspace and environment.");
        var required = input.Workspace.Composition.Topology.Applications.ToHashSet();
        var actual = input.Applications.Select(a => a.Application).ToArray();
        if (actual.Distinct().Count() != actual.Length || !required.SetEquals(actual))
            return Error.New("Preparation is incomplete or contains an unexpected application.");
        return new PreparedComposition(input);
    }
}
