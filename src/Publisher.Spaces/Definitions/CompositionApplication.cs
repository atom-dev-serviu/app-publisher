using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record CompositionApplication : DiscreteSpace<CompositionApplication>,
    Transformable<CompositionApplication.Input, CompositionApplication>
{
    public readonly record struct Input(ApplicationResourceReference Resource, CompositionProjectReference Project,
        HealthCheckPath Health, Seq<ApplicationResourceReference> ApplicationWaits, Seq<ExternalResourceReference> InfrastructureWaits);

    private CompositionApplication(Input input)
    {
        Resource = input.Resource;
        Project = input.Project;
        Health = input.Health;
        ApplicationWaits = LanguageExt.Prelude.Seq<ApplicationResourceReference>(input.ApplicationWaits.OrderBy(x => x.Value, StringComparer.Ordinal).ToArray());
        InfrastructureWaits = LanguageExt.Prelude.Seq<ExternalResourceReference>(input.InfrastructureWaits.OrderBy(x => x.Value, StringComparer.Ordinal).ToArray());
    }
    public ApplicationResourceReference Resource { get; }
    public CompositionProjectReference Project { get; }
    public HealthCheckPath Health { get; }
    public Seq<ApplicationResourceReference> ApplicationWaits { get; }
    public Seq<ExternalResourceReference> InfrastructureWaits { get; }

    public static Fin<CompositionApplication> Transform(Input input)
    {
        if (input.Resource is null || input.Project is null || input.Health is null ||
            input.ApplicationWaits.Any(x => x is null) || input.InfrastructureWaits.Any(x => x is null))
            return Error.New("An application requires valid resource, project, health and dependencies.");
        if (input.ApplicationWaits.Any(x => x == input.Resource) ||
            input.ApplicationWaits.Distinct().Count() != input.ApplicationWaits.Count() ||
            input.InfrastructureWaits.Distinct().Count() != input.InfrastructureWaits.Count())
            return Error.New("Self-dependency or duplicate WaitFor declaration.");
        return new CompositionApplication(input);
    }
}
