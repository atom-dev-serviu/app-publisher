using LanguageExt;
using Microsoft.Data.SqlClient;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

// The credential lives only in this adapter for this diagnostic operation.
// No DDL, DML, database creation, connection-string output or persistent pool.
public sealed class SqlInitialStateInspector(string connection)
{
    public IO<SqlInitialStateObservation> Observe(SqlDatabaseReference database) => IO.lift(() =>
    {
        try { return Inspect(connection, database, false); }
        catch (Exception) { throw new InvalidOperationException("SQL inspection failed. Verify catalog, TLS, connection and metadata permissions. Connection details are not logged."); }
    });

    // Test-only entry point: production never accepts untrusted certificates.
    internal static SqlInitialStateObservation InspectFixture(string connection, SqlDatabaseReference database) =>
        Inspect(connection, database, true);

    private static SqlInitialStateObservation Inspect(string connection, SqlDatabaseReference database, bool fixture) =>
        ObserveConnection(connection, database, fixture).Observation;

    internal sealed record ConnectionObservation(string ServerName, SqlInitialStateObservation Observation);

    internal static ConnectionObservation ObserveConnection(string connection, SqlDatabaseReference database, bool fixture)
    {
        var settings = new SqlConnectionStringBuilder(connection);
        if (settings.InitialCatalog != database.Value || string.IsNullOrWhiteSpace(settings.DataSource) ||
            !string.IsNullOrEmpty(settings.AttachDBFilename) || settings.UserInstance ||
            !string.IsNullOrEmpty(settings.FailoverPartner))
            throw new InvalidOperationException("SQL inspection requires an explicit existing catalog without attach or failover.");
        if (!fixture && settings.TrustServerCertificate)
            throw new InvalidOperationException("Untrusted SQL Server certificates are not accepted.");
        if (fixture && (!settings.DataSource.StartsWith("127.0.0.1,", StringComparison.Ordinal) ||
            Environment.GetEnvironmentVariable("APP_PUBLISHER_TEST_SQL") != "true" ||
            Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true"))
            throw new InvalidOperationException("SQL fixture inspection is restricted to disposable loopback CI.");
        if (settings.Encrypt != SqlConnectionEncryptOption.Strict)
            settings.Encrypt = SqlConnectionEncryptOption.Mandatory;
        settings.TrustServerCertificate = fixture;
        settings.Pooling = false;
        settings.PersistSecurityInfo = false;
        settings.Enlist = false;
        settings.ConnectTimeout = 15;
        settings.ApplicationIntent = ApplicationIntent.ReadWrite;
        using var sql = new SqlConnection(settings.ConnectionString);
        sql.Open();
        using var command = sql.CreateCommand();
        command.CommandTimeout = 20;
        command.CommandText = """
            SELECT DB_NAME(), CONVERT(int, DB_ID()),
                CONVERT(bit, CASE WHEN DATABASEPROPERTYEX(DB_NAME(), 'Updateability') = 'READ_WRITE' THEN 1 ELSE 0 END),
                CONVERT(bit, CASE WHEN USER_NAME() = 'dbo' THEN 1 ELSE 0 END),
                (SELECT COUNT_BIG(*) FROM sys.objects WHERE is_ms_shipped = 0),
                (SELECT COUNT_BIG(*) FROM sys.schemas WHERE schema_id BETWEEN 5 AND 16383),
                (SELECT COUNT_BIG(*) FROM sys.types WHERE is_user_defined = 1),
                CONVERT(nvarchar(256), SERVERPROPERTY('ServerName'));
            """;
        using var result = command.ExecuteReader(System.Data.CommandBehavior.SingleRow);
        if (!result.Read()) throw new InvalidOperationException("No database metadata was returned.");
        return new ConnectionObservation(result.GetString(7), new SqlInitialStateObservation(result.GetString(0), result.GetInt32(1),
            result.GetBoolean(2), result.GetBoolean(3), result.GetInt64(4), result.GetInt64(5), result.GetInt64(6)));
    }
}
