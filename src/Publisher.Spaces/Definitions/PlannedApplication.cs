using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record PlannedApplication : DiscreteSpace<PlannedApplication>, Transformable<PlannedApplication.Input, PlannedApplication>
{
    public readonly record struct Input(CompositionApplication Application, DeploymentBinding Binding,
        WindowsInstallDirectory Destination, IisApplicationPoolReference Pool);

    private PlannedApplication(Input input)
    {
        Application = input.Application;
        Binding = input.Binding;
        Destination = input.Destination;
        Pool = input.Pool;
    }
    public CompositionApplication Application { get; }
    public DeploymentBinding Binding { get; }
    public WindowsInstallDirectory Destination { get; }
    public IisApplicationPoolReference Pool { get; }

    // The health route is relative to the application's base, not to the IIS site root.
    public Uri HealthAddress => new(new Uri(Binding.Address.Value), Application.Health.Value.TrimStart('/'));

    public static Fin<PlannedApplication> Transform(Input input) =>
        input.Application is null || input.Binding is null || input.Destination is null || input.Pool is null ||
        input.Application.Resource != input.Binding.Resource ||
        input.Destination != input.Binding.Destination || input.Pool != input.Binding.Pool
            ? Error.New("Planned application does not correspond to its operational binding.")
            : new PlannedApplication(input);
}
