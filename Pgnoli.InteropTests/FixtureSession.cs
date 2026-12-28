using Pgnoli.Server;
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

    private FrontendMessageReader reader = null!;

    public ProtocolVersions Versions { get; init; }
    public QueryCancellationRegistry? Cancellations { get; init; }
    public TaskCompletionSource Blocked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public MessageDispatcher Connect(IMessageOutput output, FrontendMessageReader input)
    {
        reader = input;
        return dispatcher = new MessageDispatcher(Versions, output, authentication: new Login(Cancellations == null),
            simple: new Simple(this), extended: new Extended(this)) { Cancellations = Cancellations };
    }

    public Func<string, FrontendMessageReader, QueryResult>? Copy { get; init; }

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
            "select 42" or "select 43" or "select 1/$1" => RowDescription.Message.With<int>("answer", Format(0)).Build(),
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

    private sealed class Login(bool includeKey) : AuthenticationHandler
    {
        public override ValueTask<AuthenticationResult> AuthenticateAsync(SessionContext session, Message request,
            CancellationToken token)
        {
            var options = session.StartupParameters;
            if (options["user"] != "fixture" || options["database"] != "fixture")
                throw new InvalidDataException("Unexpected fixture login");
            Message[] settings = [
                ParameterStatus.ServerVersion("17.6").Build(),
                ParameterStatus.ServerEncoding("UTF8").Build(),
                ParameterStatus.ClientEncoding(session.ClientEncoding).Build(),
                ParameterStatus.WithIntegerDateTimes().Build(),
                ParameterStatus.Create("standard_conforming_strings", "on"),
                ParameterStatus.Create("DateStyle", session.DateStyle),
                ParameterStatus.Create("TimeZone", "UTC"),
            ];
            return new(AuthenticationResult.Accept(includeKey ? [.. settings, BackendKeyData.Create(1, 0)] : settings));
        }
    }

    private sealed class Simple(FixtureSession owner) : SimpleQueryHandler
    {
        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
        {
            var sql = Normalize(query.Payload.Sql);
            return new(sql.StartsWith("copy ") && owner.Copy != null
                ? owner.Copy(sql, owner.reader) : owner.ExecuteResult(new Result(sql, []), true));
        }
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
        => PgResponseWriter.Stream(async (response, ct) =>
        {
            var schema = target.Schema();
            var formats = schema == null ? "" : string.Join(",", schema.Payload.Fields.Select(f => f.FormatCode));
            Trace.Add($"{(simple ? "simple" : "extended")} {target.Sql} [{formats}]");
            if (Session.Status == TransactionStatus.FailedTransaction && target.Sql is not ("rollback" or "commit"))
            {
                await response.ErrorAsync("25P02", "current transaction is aborted, commands ignored until end of transaction block", ct);
                return;
            }

            switch (target.Sql)
            {
                case "select wait":
                    Blocked.TrySetResult();
                    await Task.Delay(Timeout.Infinite, ct);
                    return;
                case "begin":
                    Session.ReportTransaction(TransactionStatus.InTransaction);
                    await response.CompleteAsync("BEGIN", ct);
                    return;
                case "commit" or "rollback":
                    var tag = Session.Status == TransactionStatus.FailedTransaction ? "ROLLBACK" : target.Sql.ToUpperInvariant();
                    Session.ReportTransaction(TransactionStatus.Idle);
                    await response.CompleteAsync(tag, ct);
                    return;
                case "select 1/$1" or "select 1/0":
                    if (Session.Status == TransactionStatus.InTransaction)
                        Session.ReportTransaction(TransactionStatus.FailedTransaction);
                    await response.ErrorAsync("22012", "division by zero", ct);
                    return;
                case "select 43":
                    await response.WriteScalarAsync("answer", 43, ct);
                    return;
                case "select 42":
                    await response.WriteScalarAsync("answer", 42, ct);
                    return;
            }

            await WriteSamplesAsync(response, target.Sql, schema, ct);
        });

    private static async ValueTask WriteSamplesAsync(PgResponseWriter response, string sql,
        RowDescription? schema, CancellationToken ct)
    {
        if (schema == null)
            throw new InvalidDataException("Unknown fixture SQL " + sql);
        var builder = response.ResultSet();
        foreach (var field in schema.Payload.Fields)
            builder.With(field);
        await using var rows = await builder.BeginAsync(ct);
        if (!sql.EndsWith("where false"))
        {
            await rows.WriteRowAsync(ct, 1, "café 東京", 12.345678m);
            await rows.WriteRowAsync(ct, 2, null, -0.00001m);
            await rows.WriteRowAsync(ct, 3, "", 3.14159m);
        }
        await rows.CompleteAsync(ct);
    }
}
