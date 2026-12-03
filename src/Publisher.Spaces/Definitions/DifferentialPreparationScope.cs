using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Determines what may be prepared, not what may be installed. A blocked
// participant blocks the entire preparation; no partial success is admissible.
public sealed record DifferentialPreparationScope : DiscreteSpace<DifferentialPreparationScope>,
    Transformable<DifferentialPreparationScope.Input, DifferentialPreparationScope>
{
    public readonly record struct Input(DifferentialPublicationCandidate Candidate);

    private DifferentialPreparationScope(DifferentialPublicationCandidate candidate,
        Seq<CompositionApplication> selected, Seq<CompositionApplication> conserved)
    {
        Candidate = candidate;
        Selected = selected;
        Conserved = conserved;
    }

    public DifferentialPublicationCandidate Candidate { get; }
    public Seq<CompositionApplication> Selected { get; }
    public Seq<CompositionApplication> Conserved { get; }

    public static Fin<DifferentialPreparationScope> Transform(Input input)
    {
        var plan = input.Candidate;
        if (plan is null || plan.HasBlocks)
            return Error.New("Differential preparation requires a complete candidate without any Block decisions.");

        var decisions = plan.Decisions.ToArray();
        var applications = plan.Objective.Topology.Applications.ToArray();
        if (decisions.Length != applications.Length ||
            decisions.Select(d => d.Application).Distinct().Count() != decisions.Length ||
            !applications.ToHashSet().SetEquals(decisions.Select(d => d.Application)) ||
            decisions.Any(d => d.Operation is null ||
                d.Operation != DifferentialOperationKind.Install &&
                d.Operation != DifferentialOperationKind.Conserve &&
                d.Operation != DifferentialOperationKind.Update))
            return Error.New("Differential preparation requires unambiguous and complete operation coverage.");

        var selected = new List<CompositionApplication>();
        var conserved = new List<CompositionApplication>();
        foreach (var resource in plan.Objective.Topology.StartupOrder)
        {
            var decision = decisions.Single(d => d.Application.Resource == resource);
            if (decision.Operation == DifferentialOperationKind.Conserve)
                conserved.Add(decision.Application);
            else
                selected.Add(decision.Application);
        }
        if (selected.Count == 0)
            return Error.New("The verified differential candidate needs no preparation.");

        return new DifferentialPreparationScope(plan,
            LanguageExt.Prelude.Seq<CompositionApplication>(selected.ToArray()),
            LanguageExt.Prelude.Seq<CompositionApplication>(conserved.ToArray()));
    }
}
