using LanguageExt;
using Microsoft.Data.SqlClient;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Prerequisites;
using Publisher.Work.Prerequisites.Features;

namespace Publisher.RegressionTests;

public sealed class SqlPrerequisiteTests
{
    private static T Success<T>(Fin<T> value) => value.Match(Succ: v => v, Fail: e => throw new InvalidOperationException(e.ToString()));
    private static SqlDatabaseReference Database => Success(SqlDatabaseReference.Transform(new("FixtureInitial")));

    [Fact]
    public void Initial_database_rejects_wrong_catalog_nonempty_or_insufficient_visibility()
    {
        var good = new SqlInitialStateObservation(Database.Value, 5, true, true, 0, 0, 0);
        Assert.True(InitialSqlDatabase.Transform(new(Database, good)).Match(Succ: _ => true, Fail: _ => false));
        foreach (var bad in new[] { good with { DatabaseName = "Other" }, good with { DatabaseId = 1 },
            good with { OwnerVisibility = false }, good with { ReadWrite = false },
            good with { UserObjects = 1 }, good with { UserSchemas = 1 }, good with { UserTypes = 1 } })
            Assert.True(InitialSqlDatabase.Transform(new(Database, bad)).Match(Succ: _ => false, Fail: _ => true));
        Assert.True(SqlDatabaseReference.Transform(new("master")).Match(Succ: _ => false, Fail: _ => true));
    }

    [Fact]
    public void Metadata_check_is_deferred_and_sql_secret_is_not_returned_on_rejection()
    {
        int calls = 0;
        var runtime = new DatabasePrerequisiteAlgebra(db => IO.lift(() =>
        {
            calls++;
            return new SqlInitialStateObservation(db.Value, 5, true, true, 0, 0, 0);
        }));
        var effect = CheckInitialDatabase.Get(new(Database));
        Assert.Equal(0, calls);
        Success(effect.Run(runtime));
        Assert.Equal(1, calls);
        const string secret = "synthetic-never-print";
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using var input = new StringReader("Server=127.0.0.1;Database=Other;User ID=test;Password=" + secret + ";TrustServerCertificate=True");
        Assert.Equal(2, Publisher.Hosting.CommandLine.Run(["database", "check", Database.Value, "--sql-connection-stdin"],
            stdout, stderr, input: input));
        Assert.DoesNotContain(secret, stdout.ToString() + stderr.ToString());
    }

    [Fact]
    public void Disposable_sql_fixture_observes_empty_and_then_rejects_objects_and_hidden_metadata()
    {
        if (Environment.GetEnvironmentVariable("APP_PUBLISHER_TEST_SQL") != "true") return;
        Assert.Equal("true", Environment.GetEnvironmentVariable("GITHUB_ACTIONS"));
        var raw = Environment.GetEnvironmentVariable("APP_PUBLISHER_TEST_SQL_CONNECTION")!;
        var settings = new SqlConnectionStringBuilder(raw);
        Assert.StartsWith("127.0.0.1,", settings.DataSource);
        settings.InitialCatalog = "master";
        settings.Pooling = false;
        using var admin = new SqlConnection(settings.ConnectionString);
        admin.Open();
        void Execute(SqlConnection connection, string text)
        {
            using var command = connection.CreateCommand();
            command.CommandText = text;
            command.ExecuteNonQuery();
        }
        Execute(admin, "CREATE DATABASE FixtureInitial");
        try
        {
            settings.InitialCatalog = Database.Value;
            var observation = SqlInitialStateInspector.InspectFixture(settings.ConnectionString, Database);
            Assert.True(InitialSqlDatabase.Transform(new(Database, observation)).Match(Succ: _ => true, Fail: _ => false));
            var runtime = new SqlConnectionStringBuilder(settings.ConnectionString);
            var password = "Aa1!" + Guid.NewGuid().ToString("N");
            Execute(admin, "CREATE LOGIN FixturePublisherRuntime WITH PASSWORD = '" + password + "'");
            runtime.UserID = "FixturePublisherRuntime";
            runtime.Password = password;
            using var database = new SqlConnection(settings.ConnectionString);
            database.Open();
            Execute(database, "CREATE USER FixturePublisherRuntime FOR LOGIN FixturePublisherRuntime");
            Assert.Equal(2, SharedInitialDatabaseInspector.Verify(settings.ConnectionString,
                [runtime.ConnectionString, settings.ConnectionString], fixture: true));
            var wrong = new SqlConnectionStringBuilder(runtime.ConnectionString) { InitialCatalog = "master" };
            Assert.Throws<InvalidOperationException>(() => SharedInitialDatabaseInspector.Verify(settings.ConnectionString,
                [wrong.ConnectionString], fixture: true));
            var invalid = new SqlConnectionStringBuilder(runtime.ConnectionString) { Password = "not-the-password" };
            var rejected = Assert.Throws<InvalidOperationException>(() => SharedInitialDatabaseInspector.Verify(settings.ConnectionString,
                [invalid.ConnectionString], fixture: true));
            Assert.DoesNotContain(password, rejected.ToString());
            Assert.DoesNotContain("not-the-password", rejected.ToString());
            Execute(database, "CREATE TABLE dbo.Example (Id int NOT NULL)");
            Assert.Throws<InvalidOperationException>(() => SharedInitialDatabaseInspector.Verify(settings.ConnectionString,
                [runtime.ConnectionString], fixture: true));
            var occupied = SqlInitialStateInspector.InspectFixture(settings.ConnectionString, Database);
            Assert.True(occupied.UserObjects > 0);
            Assert.True(InitialSqlDatabase.Transform(new(Database, occupied)).Match(Succ: _ => false, Fail: _ => true));
        }
        finally
        {
            Execute(admin, "DROP DATABASE FixtureInitial");
            Execute(admin, "IF EXISTS (SELECT 1 FROM sys.server_principals WHERE name = 'FixturePublisherRuntime') DROP LOGIN FixturePublisherRuntime");
        }
    }
}
