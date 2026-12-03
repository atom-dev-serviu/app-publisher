using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record CompositionTopology : DiscreteSpace<CompositionTopology>,
    Transformable<CompositionTopology.Input, CompositionTopology>
{
    public readonly record struct Input(AppHostObservation Observation);
    private CompositionTopology(Seq<CompositionApplication> applications, Seq<ApplicationResourceReference> order)
    {
        Applications = applications;
        StartupOrder = order;
    }
    public Seq<CompositionApplication> Applications { get; }
    public Seq<ApplicationResourceReference> StartupOrder { get; }

    public static Fin<CompositionTopology> Transform(Input input)
    {
        if (input.Observation is null || input.Observation.Applications.IsDefaultOrEmpty)
            return Error.New("A Composition requires at least one deployable application.");
        var applications = new List<CompositionApplication>();
        var errors = new List<string>();
        foreach (var raw in input.Observation.Applications)
        {
            if (raw is null || raw.ApplicationWaits.IsDefault || raw.InfrastructureWaits.IsDefault)
                return Error.New("Incomplete application observation.");
            var app = from name in ApplicationResourceReference.Transform(new(raw.Resource))
                      from project in CompositionProjectReference.Transform(new(raw.Project))
                      from health in HealthCheckPath.Transform(new(raw.Health))
                      from waits in Parse(raw.ApplicationWaits, n => ApplicationResourceReference.Transform(new(n)))
                      from external in Parse(raw.InfrastructureWaits, n => ExternalResourceReference.Transform(new(n)))
                      from accepted in CompositionApplication.Transform(new(name, project, health, waits, external))
                      select accepted;
            app.Match(Succ: a => { applications.Add(a); return true; },
                Fail: e => { errors.Add($"{raw.Resource}: {e}"); return false; });
        }
        if (errors.Count != 0) return Error.New(string.Join(Environment.NewLine, errors));
        if (applications.Select(a => a.Resource).Distinct().Count() != applications.Count)
            return Error.New("Duplicate AppHost application resource.");
        if (applications.Select(a => a.Project.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count() != applications.Count)
            return Error.New("Ambiguous or duplicate application project reference.");
        var names = applications.Select(a => a.Resource).ToHashSet();
        if (applications.Any(a => a.ApplicationWaits.Any(d => !names.Contains(d))))
            return Error.New("Unresolved application dependency.");

        // Deterministic topological order. External infrastructure is not
        // installed or started by the Publisher.
        var remaining = applications.OrderBy(a => a.Resource.Value, StringComparer.Ordinal).ToList();
        var order = new List<ApplicationResourceReference>();
        var completed = new System.Collections.Generic.HashSet<ApplicationResourceReference>();
        while (remaining.Count != 0)
        {
            var next = remaining.FirstOrDefault(a => a.ApplicationWaits.All(completed.Contains));
            if (next is null) return Error.New("Cyclic application startup dependency.");
            remaining.Remove(next);
            completed.Add(next.Resource);
            order.Add(next.Resource);
        }

        return new CompositionTopology(
            LanguageExt.Prelude.Seq<CompositionApplication>(applications.OrderBy(a => a.Resource.Value, StringComparer.Ordinal).ToArray()),
            LanguageExt.Prelude.Seq<ApplicationResourceReference>(order.ToArray()));
    }

    private static Fin<Seq<T>> Parse<T>(IEnumerable<string> values, Func<string, Fin<T>> transform)
    {
        var result = new List<T>();
        var errors = new List<string>();
        foreach (var value in values)
            transform(value).Match(Succ: v => { result.Add(v); return true; },
                Fail: e => { errors.Add(e.ToString()); return false; });
        return errors.Count == 0 ? Fin.Succ(LanguageExt.Prelude.Seq<T>(result.ToArray()))
            : Fin.Fail<Seq<T>>(Error.New(string.Join(Environment.NewLine, errors)));
    }
}
