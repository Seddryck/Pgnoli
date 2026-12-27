using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.InteropTests;

internal sealed class FixtureSession : IDisposable
{
    private MessageDispatcher? dispatcher;
    private SessionContext Session => dispatcher!.Session!;
    public void Dispose() => dispatcher?.Dispose();

    public MessageDispatcher Connect(IMessageOutput output)
        => dispatcher = new MessageDispatcher(output, authentication: new Login(),
            simple: new Simple(this), extended: new Extended(this));

    public List<string> Trace { get; } = [];

    private record Result(string Sql, EncodingFormat[] Formats)
    {
        public EncodingFormat Format(int index) => Formats.Length switch
        {
            0 => EncodingFormat.Text,
            1 => Formats[0],
            _ => Formats[index]
        };

        public RowDescription? Schema() => Sql switch
        {
            "select * from samples" or "select * from samples where false" or "select * from samples where id >= $1"
                => RowDescription.Message.With<int>("id", Format(0)).With<string>("label", Format(1))
                    .With<decimal>("amount", Format(2)).Build(),
            "select 42" or "select 1/$1" => RowDescription.Message.With<int>("answer", Format(0)).Build(),
            _ => null
        };
    }

    private static string Normalize(string sql) => sql.Trim().TrimEnd(';').ToLowerInvariant();

    private Result Bound(string name)
    {
        var portal = Session.GetPortal(name);
        return new Result(Normalize(portal.Statement.Parse.Sql), portal.Binding.ResultsFormat.GetAll());
    }

    private void Validate(Bind.BindPayload bind)
    {
        var sql = Normalize(Session.GetStatement(bind.Source).Parse.Sql);
        if (sql.Contains("$1"))
        {
            var parameter = bind.Parameters.Single();
            byte expected = sql == "select 1/$1" ? (byte)0 : (byte)1;
            byte[] bytes = parameter.EncodingFormat == EncodingFormat.Text
                ? [(byte)('0' + expected)] : [0, 0, 0, expected];
            if (parameter.Value is not { } value || !value.SequenceEqual(bytes))
                throw new InvalidDataException("Expected fixture parameter " + expected);
        }
    }

    private sealed class Login : AuthenticationHandler
    {
        public override ValueTask<AuthenticationResult> AuthenticateAsync(SessionContext session, Message request,
            CancellationToken token)
        {
            var options = session.StartupParameters;
            if (options["user"] != "fixture" || options["database"] != "fixture")
                throw new InvalidDataException("Unexpected fixture login");
            return new(AuthenticationResult.Accept(
                ParameterStatus.ServerVersion("17.6").Build(),
                ParameterStatus.ServerEncoding("UTF8").Build(),
                ParameterStatus.ClientEncoding(session.ClientEncoding).Build(),
                ParameterStatus.WithIntegerDateTimes().Build(),
                ParameterStatus.Create("standard_conforming_strings", "on"),
                ParameterStatus.Create("DateStyle", session.DateStyle),
                ParameterStatus.Create("TimeZone", "UTC"),
                BackendKeyData.Create(1, 0)));
        }
    }

    private sealed class Simple(FixtureSession owner) : SimpleQueryHandler
    {
        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
            => new(owner.ExecuteResult(new Result(Normalize(query.Payload.Sql), []), true));
    }

    private sealed class Extended(FixtureSession owner) : ExtendedQueryHandler
    {
        public override ValueTask<Preparation> PrepareAsync(SessionContext session, Parse parse, CancellationToken token)
        {
            var result = new Result(Normalize(parse.Payload.Sql), []);
            return new(new Preparation(result.Schema()?.Payload.Fields ?? [],
                result.Sql.Contains("$1") ? [23] : []));
        }

        public override ValueTask<ErrorResponse?> BindAsync(SessionContext session, Bind bind, CancellationToken token)
        {
            owner.Validate(bind.Payload);
            return default;
        }

        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Execute execute, CancellationToken token)
            => new(owner.ExecuteResult(owner.Bound(execute.Payload.Name), false));
    }

    private QueryResult ExecuteResult(Result target, bool simple)
    {
        var frames = Run(target, simple).ToArray();
        return frames.LastOrDefault() is ErrorResponse error
            ? QueryResult.Fail(error, frames[..^1])
            : QueryResult.Complete(frames);
    }

    private ErrorResponse Fail(string sqlState, string message)
    {
        if (Session.Status == TransactionStatus.InTransaction)
            Session.ReportTransaction(TransactionStatus.FailedTransaction);
        return ErrorResponse.Error(sqlState, message).Build();
    }

    private CommandComplete EndTransaction(string sql)
    {
        var tag = Session.Status == TransactionStatus.FailedTransaction ? "ROLLBACK" : sql.ToUpperInvariant();
        Session.ReportTransaction(TransactionStatus.Idle);
        return CommandComplete.Create(tag);
    }

    private IEnumerable<Message> Run(Result portal, bool simple)
    {
        var schema = portal.Schema();
        var formats = schema == null ? "" : string.Join(",", schema.Payload.Fields.Select(f => f.FormatCode));
        Trace.Add($"{(simple ? "simple" : "extended")} {portal.Sql} [{formats}]");
        if (Session.Status == TransactionStatus.FailedTransaction && portal.Sql is not ("rollback" or "commit"))
        {
            yield return Fail("25P02", "current transaction is aborted, commands ignored until end of transaction block");
            yield break;
        }

        switch (portal.Sql)
        {
            case "begin":
                Session.ReportTransaction(TransactionStatus.InTransaction);
                yield return CommandComplete.Create("BEGIN");
                yield break;
            case "commit" or "rollback":
                yield return EndTransaction(portal.Sql);
                yield break;
            case "select 1/$1" or "select 1/0":
                yield return Fail("22012", "division by zero");
                yield break;
        }

        if (schema == null)
            throw new InvalidDataException("Unknown fixture SQL " + portal.Sql);
        if (simple)
            yield return schema;
        foreach (var reply in SelectRows(portal.Sql, schema))
            yield return reply;
    }

    private IEnumerable<Message> SelectRows(string sql, RowDescription schema)
    {
        var rows = Session.UseRows(schema.Payload.Fields);
        if (sql == "select 42")
        {
            yield return rows.Build(42);
            yield return CommandComplete.Select(1).Build();
        }
        else if (sql.EndsWith("where false"))
            yield return CommandComplete.Select(0).Build();
        else
        {
            yield return rows.Build(1, "café 東京", 12.345678m);
            yield return rows.Build(2, null, -0.00001m);
            yield return rows.Build(3, "", 3.14159m);
            yield return CommandComplete.Select(3).Build();
        }
    }
}
