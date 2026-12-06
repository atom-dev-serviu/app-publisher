using System.Collections.Immutable;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Deliberately NOT a PreparedComposition: the latter guarantees preparation of
// every application, whereas this value must contain exactly the changed ones.
public sealed record PreparedDifferentialComposition : DiscreteSpace<PreparedDifferentialComposition>,
    Transformable<PreparedDifferentialComposition.Input, PreparedDifferentialComposition>
{
    public readonly record struct Input(DifferentialPreparationScope Scope, PreparationWorkspace Workspace,
        ImmutableArray<PreparedApplication> Applications);

    private PreparedDifferentialComposition(Input input)
    {
        Scope = input.Scope;
        Workspace = input.Workspace;
        Applications = LanguageExt.Prelude.Seq<PreparedApplication>(input.Scope.Selected
            .Select(app => input.Applications.Single(a => a.Application == app)).ToArray());
    }

    public DifferentialPreparationScope Scope { get; }
    public PreparationWorkspace Workspace { get; }
    public DeploymentEnvironment Environment => Scope.Candidate.Bindings.Environment;
    public Seq<PreparedApplication> Applications { get; }

    public static Fin<PreparedDifferentialComposition> Transform(Input input)
    {
        if (input.Scope is null || input.Workspace is null || input.Applications.IsDefault ||
            input.Scope.Candidate.Objective != input.Workspace.Composition)
            return Error.New("Differential preparation requires the exact originally verified Composition.");

        var expected = input.Scope.Selected.ToHashSet();
        var actual = input.Applications.Select(a => a?.Application).ToArray();
        if (input.Applications.Any(a => a is null ||
            a.WorkspaceId != input.Workspace.Id || a.Environment != input.Scope.Candidate.Bindings.Environment) ||
            actual.Distinct().Count() != actual.Length ||
            !expected.SetEquals(actual))
            return Error.New("Differential preparation must contain exactly the selected applications in one owned workspace.");

        return new PreparedDifferentialComposition(input);
    }
}
