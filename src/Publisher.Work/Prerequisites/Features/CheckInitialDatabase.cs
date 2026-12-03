using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using VSlices.Work;

namespace Publisher.Work.Prerequisites.Features;

public sealed class CheckInitialDatabase : Feature<CheckInitialDatabase, CheckInitialDatabase.Algebra,
    CheckInitialDatabase.Request, CheckInitialDatabase.Response>
{
    public interface Algebra { IO<SqlInitialStateObservation> Observe(SqlDatabaseReference database); }
    public sealed record Request(SqlDatabaseReference Database);
    public sealed class Response
    {
        private Response(InitialSqlDatabase database) => Database = database;
        public InitialSqlDatabase Database { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(InitialSqlDatabase database);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from observation in alg.Observe(request.Database)
        from accepted in InitialSqlDatabase.Transform(new(request.Database, observation))
        select NewResponse(accepted);
}
