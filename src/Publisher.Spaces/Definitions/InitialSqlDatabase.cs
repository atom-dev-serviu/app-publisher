using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Empty user schema metadata observed under the database owner context.
// This does not authorize changes or prove that every application uses this catalog.
public sealed record InitialSqlDatabase : DiscreteSpace<InitialSqlDatabase>,
    Transformable<InitialSqlDatabase.Input, InitialSqlDatabase>
{
    public readonly record struct Input(SqlDatabaseReference Expected, SqlInitialStateObservation Observation);
    private InitialSqlDatabase(SqlDatabaseReference database, int databaseId)
    {
        Database = database;
        ObservedDatabaseId = databaseId;
    }
    public SqlDatabaseReference Database { get; }
    public int ObservedDatabaseId { get; }

    public static Fin<InitialSqlDatabase> Transform(Input input)
    {
        if (input.Expected is null || input.Observation is null)
            return Error.New("Expected database and read-only metadata evidence are required.");
        var observed = input.Observation;
        if (observed.DatabaseName != input.Expected.Value || observed.DatabaseId <= 4)
            return Error.New("Connected catalog does not match the requested user database.");
        if (!observed.ReadWrite) return Error.New("Initial database must be read-write.");
        if (!observed.OwnerVisibility)
            return Error.New("Metadata visibility is insufficient to certify empty initial database; obtain evidence from the database owner.");
        if (observed.UserObjects != 0 || observed.UserSchemas != 0 || observed.UserTypes != 0)
            return Error.New("Database contains user-defined objects, schemas or types; first installation is not admissible.");
        return new InitialSqlDatabase(input.Expected, observed.DatabaseId);
    }
}
