using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record DeploymentBinding : DiscreteSpace<DeploymentBinding>, Transformable<DeploymentBinding.Input, DeploymentBinding>
{
    public readonly record struct Input(ProfileName Profile, DeploymentEnvironment Environment, ApplicationResourceReference Resource,
        IisApplicationReference Application, ApplicationBaseAddress Address,
        WindowsInstallDirectory Destination, IisApplicationPoolReference Pool);

    private DeploymentBinding(Input input)
    {
        Profile = input.Profile;
        Environment = input.Environment;
        Resource = input.Resource;
        Application = input.Application;
        Address = input.Address;
        Destination = input.Destination;
        Pool = input.Pool;
    }
    public ProfileName Profile { get; }
    public DeploymentEnvironment Environment { get; }
    public ApplicationResourceReference Resource { get; }
    public IisApplicationReference Application { get; }
    public ApplicationBaseAddress Address { get; }
    public WindowsInstallDirectory Destination { get; }
    public IisApplicationPoolReference Pool { get; }

    public static Fin<DeploymentBinding> Transform(Input input) =>
        input.Profile is null || input.Environment is null || input.Resource is null ||
        input.Application is null || input.Address is null || input.Destination is null || input.Pool is null
            ? Error.New("A binding requires profile, environment, resource, IIS reference, address, authorized physical directory and pool.")
            : new DeploymentBinding(input);
}
