using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// An external IIS application is identified by site + virtual application path.
// Physical path and application pool must be observed from IIS, not invented here.
public sealed record IisApplicationReference : DiscreteSpace<IisApplicationReference>,
    Transformable<IisApplicationReference.Input, IisApplicationReference>
{
    public readonly record struct Input(string SiteName, string VirtualPath);
    private IisApplicationReference(string siteName, string virtualPath)
    {
        SiteName = siteName;
        VirtualPath = virtualPath;
    }
    public string SiteName { get; }
    public string VirtualPath { get; }

    public static Fin<IisApplicationReference> Transform(Input input)
    {
        if (string.IsNullOrWhiteSpace(input.SiteName) || input.SiteName.Any(c => char.IsControl(c) || c is '/' or '\\'))
            return Error.New("IIS site name is invalid.");
        if (input.VirtualPath is null || !input.VirtualPath.StartsWith('/') ||
            input.VirtualPath.Any(c => char.IsControl(c) || c is '\\' or '?' or '#' or '%') ||
            (input.VirtualPath != "/" && input.VirtualPath[1..].Split('/').Any(p => p is "" or "." or "..")))
            return Error.New("IIS virtual application path must be / or an absolute path with nonempty segments.");
        return new IisApplicationReference(input.SiteName, input.VirtualPath);
    }
}
