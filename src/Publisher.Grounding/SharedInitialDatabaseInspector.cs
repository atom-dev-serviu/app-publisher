using Microsoft.Data.SqlClient;
using Publisher.Spaces.Definitions;

namespace Publisher.Grounding;

// No returned credentials. Owner observation establishes emptiness; each
// separately configured runtime SQL login must reach the same catalog.
internal static class SharedInitialDatabaseInspector
{
    internal static int Verify(string? audit, IReadOnlyList<string> runtimeConnections, bool fixture = false)
    {
        if (runtimeConnections.Count == 0)
        {
            if (audit is not null) throw new InvalidOperationException("Unexpected SQL audit credential for a contract without SQL requirements.");
            return 0;
        }
        try
        {
            if (audit is null) throw new InvalidOperationException();
            var owner = Settings(audit, fixture, runtime: false);
            var database = SqlDatabaseReference.Transform(new(owner.InitialCatalog)).Match(
                Succ: d => d, Fail: _ => throw new InvalidOperationException());
            var runtimeSettings = runtimeConnections.Select(connection => Settings(connection, fixture, runtime: true)).ToArray();
            // Reject different targets before sending any credentials to SQL.
            if (runtimeSettings.Any(s => !s.DataSource.Equals(owner.DataSource, StringComparison.OrdinalIgnoreCase) ||
                s.InitialCatalog != owner.InitialCatalog))
                throw new InvalidOperationException();
            var initial = SqlInitialStateInspector.ObserveConnection(owner.ConnectionString, database, fixture);
            if (string.IsNullOrWhiteSpace(initial.ServerName) ||
                InitialSqlDatabase.Transform(new(database, initial.Observation)).IsFail)
                throw new InvalidOperationException();
            foreach (var settings in runtimeSettings)
            {
                var current = SqlInitialStateInspector.ObserveConnection(settings.ConnectionString, database, fixture);
                if (!current.ServerName.Equals(initial.ServerName, StringComparison.OrdinalIgnoreCase) ||
                    current.Observation.DatabaseId != initial.Observation.DatabaseId ||
                    current.Observation.DatabaseName != database.Value || !current.Observation.ReadWrite)
                    throw new InvalidOperationException();
            }
            return runtimeSettings.Length;
        }
        catch (Exception)
        {
            throw new InvalidOperationException("Shared initial SQL verification failed. Verify declared targets, encrypted connections, audit visibility and runtime credentials.");
        }
    }

    private static SqlConnectionStringBuilder Settings(string connection, bool fixture, bool runtime)
    {
        var settings = new SqlConnectionStringBuilder(connection);
        if (string.IsNullOrWhiteSpace(settings.DataSource) || string.IsNullOrWhiteSpace(settings.InitialCatalog) ||
            !string.IsNullOrEmpty(settings.AttachDBFilename) || settings.UserInstance ||
            !string.IsNullOrEmpty(settings.FailoverPartner) || settings.ApplicationIntent != ApplicationIntent.ReadWrite ||
            (settings.TrustServerCertificate && !fixture) ||
            (settings.Encrypt != SqlConnectionEncryptOption.Mandatory && settings.Encrypt != SqlConnectionEncryptOption.Strict) ||
            // Integrated login would exercise Publisher's identity, not the
            // worker identity. Reject instead of claiming that was verified.
            (runtime && (settings.IntegratedSecurity || string.IsNullOrEmpty(settings.UserID) ||
                string.IsNullOrEmpty(settings.Password) ||
                settings.Authentication is not (SqlAuthenticationMethod.NotSpecified or SqlAuthenticationMethod.SqlPassword))))
            throw new InvalidOperationException();
        return settings;
    }
}
