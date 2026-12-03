namespace Publisher.Spaces.Evidence;

// Unaccepted operator input. Null means a field is omitted; explicit empty
// values are not defaults. Only the derived bindings become profile authority.
public sealed record ProfileGenerationInput(EnvironmentGenerationInput[] Environments);
public sealed record EnvironmentGenerationInput(string Environment, GenerationDefaults? Defaults,
    Dictionary<string, ApplicationOverride>? Overrides);
public sealed record GenerationDefaults(string? PhysicalRoot, string? SiteNamePattern, string? ApplicationPoolPattern,
    string? VirtualPathPattern, string? BaseAddressPattern);
public sealed record ApplicationOverride(string? PhysicalPath, string? SiteName, string? ApplicationPool,
    string? VirtualPath, string? BaseAddress);
