using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record DeploymentEnvironment : MaintainedSpace<DeploymentEnvironment>, Transformable<DeploymentEnvironment.Input, DeploymentEnvironment>
{
    public readonly record struct Input(string Value);
    private DeploymentEnvironment(string value) => Value = value;
    public string Value { get; }

    public static DeploymentEnvironment Staging { get; } = new("Staging");
    public static DeploymentEnvironment Production { get; } = new("Production");
    public static Seq<DeploymentEnvironment> All => LanguageExt.Prelude.Seq(Staging, Production);

    public static Fin<DeploymentEnvironment> Transform(Input input) => input.Value switch
    {
        "Staging" => Staging,
        "Production" => Production,
        _ => Error.New("Environment must be explicitly Staging or Production.")
    };
}
