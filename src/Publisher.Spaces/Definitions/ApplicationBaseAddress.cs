using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record ApplicationBaseAddress : DiscreteSpace<ApplicationBaseAddress>,
    Transformable<ApplicationBaseAddress.Input, ApplicationBaseAddress>
{
    public readonly record struct Input(string Value);
    private ApplicationBaseAddress(string value) => Value = value;
    public string Value { get; }

    public static Fin<ApplicationBaseAddress> Transform(Input input)
    {
        if (!Uri.TryCreate(input.Value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            return Error.New("Expected an HTTP(S) application base address without credentials, query or fragment.");
        var address = uri.AbsoluteUri;
        return new ApplicationBaseAddress(address.EndsWith('/') ? address : address + "/");
    }
}
