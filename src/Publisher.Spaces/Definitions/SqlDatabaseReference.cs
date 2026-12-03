using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// External SQL Server catalog identity within the operator-provided connection.
// The name alone does not identify a physical SQL Server instance.
public sealed record SqlDatabaseReference : DiscreteSpace<SqlDatabaseReference>,
    Transformable<SqlDatabaseReference.Input, SqlDatabaseReference>
{
    public readonly record struct Input(string Value);
    private SqlDatabaseReference(string value) => Value = value;
    public string Value { get; }

    public static Fin<SqlDatabaseReference> Transform(Input input) =>
        string.IsNullOrWhiteSpace(input.Value) || input.Value.Length > 128 || input.Value.Any(char.IsControl) ||
        new[] { "master", "model", "msdb", "tempdb" }.Contains(input.Value, StringComparer.OrdinalIgnoreCase)
            ? Fin.Fail<SqlDatabaseReference>(Error.New("An explicit non-system SQL Server catalog name is required."))
            : Fin.Succ(new SqlDatabaseReference(input.Value));
}
