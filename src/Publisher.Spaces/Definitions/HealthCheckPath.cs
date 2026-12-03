using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Application-relative HTTP health route.
public sealed record HealthCheckPath : DiscreteSpace<HealthCheckPath>, Transformable<HealthCheckPath.Input, HealthCheckPath>
{
    public readonly record struct Input(string Value);
    private HealthCheckPath(string value) => Value = value;
    public string Value { get; }
    public static Fin<HealthCheckPath> Transform(Input input)
    {
        if (string.IsNullOrWhiteSpace(input.Value) || !input.Value.StartsWith('/') ||
            input.Value.Any(c => char.IsControl(c) || c is '\\' or '?' or '#' or '%' or ':' || char.IsWhiteSpace(c)) ||
            (input.Value != "/" && input.Value[1..].Split('/').Any(p => p is "" or "." or "..")))
            return Error.New("Expected an application-relative health route without traversal, query or fragment.");
        return new HealthCheckPath(input.Value);
    }
}
