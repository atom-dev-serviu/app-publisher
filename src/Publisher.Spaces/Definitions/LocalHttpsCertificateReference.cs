using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Windows certificate thumbprint: an external public identity, not a private
// key, password, proof of trust or authorization to install certificates.
public sealed record LocalHttpsCertificateReference : DiscreteSpace<LocalHttpsCertificateReference>,
    Transformable<LocalHttpsCertificateReference.Input, LocalHttpsCertificateReference>
{
    public readonly record struct Input(string Value);
    private LocalHttpsCertificateReference(string value) => Value = value;
    public string Value { get; }
    public static Fin<LocalHttpsCertificateReference> Transform(Input input) =>
        input.Value is { Length: 40 } && input.Value.All(char.IsAsciiHexDigit)
            ? Fin.Succ(new LocalHttpsCertificateReference(input.Value.ToUpperInvariant()))
            : Fin.Fail<LocalHttpsCertificateReference>(Error.New("Expected the 40 hexadecimal characters of an existing Windows certificate thumbprint."));
}
