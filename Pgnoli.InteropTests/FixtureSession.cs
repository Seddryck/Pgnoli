using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Authentication;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.InteropTests;

internal sealed class FixtureSession
{
    private readonly Dictionary<string, string> statements = new();
    private readonly Dictionary<string, Portal> portals = new();
    private readonly TypeHandlerFactory handlers = new(new DateStyleFactory().Instantiate("ISO, YMD"));
    private char state = 'I';
    private bool recovering;
    public List<string> Trace { get; } = [];

    private record Portal(string Sql, EncodingFormat[] Formats)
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

    private Message Ready()
    {
        Trace.Add("state " + state);
        return ReadyForQuery.Create(state);
    }

    private void BindPortal(Bind.BindPayload bind)
    {
        var sql = statements[bind.Source];
        if (sql.Contains("$1"))
        {
            var parameter = bind.Parameters.Single();
            byte expected = sql == "select 1/$1" ? (byte)0 : (byte)1;
            byte[] bytes = parameter.EncodingFormat == EncodingFormat.Text
                ? [(byte)('0' + expected)] : [0, 0, 0, expected];
            if (parameter.Value is not { } value || !value.SequenceEqual(bytes))
                throw new InvalidDataException("Expected fixture parameter " + expected);
        }
        portals[bind.Destination] = new Portal(sql, bind.ResultsFormat.GetAll());
    }

    private IEnumerable<Message> DescribeTarget(Describe.DescribePayload target)
    {
        Portal portal;
        if (target.PortalType == PortalType.PreparedStatement)
        {
            portal = new Portal(statements[target.Name], []);
            var parameters = new ParameterDescription.ParameterDescriptionBuilder();
            if (portal.Sql.Contains("$1"))
                parameters.With(23); // int4
            yield return parameters.Build();
        }
        else
            portal = portals[target.Name];
        yield return (Message?)portal.Schema() ?? NoData.Create();
    }

    public IEnumerable<Message> Respond(Message request)
    {
        if (recovering && request is not Sync)
            yield break;

        switch (request)
        {
            case Startup startup when startup.Payload.Options["user"] == "fixture"
                && startup.Payload.Options["database"] == "fixture":
                yield return Ok.Create();
                yield return ParameterStatus.ServerVersion("17.6").Build();
                yield return ParameterStatus.ServerEncoding("UTF8").Build();
                yield return ParameterStatus.ClientEncoding("UTF8").Build();
                yield return ParameterStatus.WithIntegerDateTimes().Build();
                yield return ParameterStatus.Create("standard_conforming_strings", "on");
                yield return ParameterStatus.Create("DateStyle", "ISO, YMD");
                yield return ParameterStatus.Create("TimeZone", "UTC");
                yield return BackendKeyData.Create(1, 0);
                yield return Ready();
                break;
            case Query query:
                foreach (var reply in Run(new Portal(Normalize(query.Payload.Sql), []), true))
                    yield return reply;
                yield return Ready();
                break;
            case Parse parse:
                statements[parse.Payload.Name] = Normalize(parse.Payload.Sql);
                yield return ParseComplete.Create();
                break;
            case Bind bind:
                BindPortal(bind.Payload);
                yield return BindComplete.Create();
                break;
            case Describe describe:
                foreach (var reply in DescribeTarget(describe.Payload))
                    yield return reply;
                break;
            case Execute execute:
                foreach (var reply in Run(portals[execute.Payload.Name], false))
                    yield return reply;
                break;
            case Close close:
                if (close.Payload.PortalType == PortalType.PreparedStatement)
                    statements.Remove(close.Payload.Name);
                else
                    portals.Remove(close.Payload.Name);
                yield return CloseComplete.Create();
                break;
            case Flush:
                break;
            case Sync:
                recovering = false;
                yield return Ready();
                break;
            default:
                throw new InvalidDataException(request.GetType().Name);
        }
    }

    private ErrorResponse Fail(bool simple, string sqlState, string message)
    {
        recovering = !simple;
        if (state == 'T')
            state = 'E';
        return ErrorResponse.Error(sqlState, message).Build();
    }

    private CommandComplete EndTransaction(string sql)
    {
        var tag = state == 'E' ? "ROLLBACK" : sql.ToUpperInvariant();
        state = 'I';
        return CommandComplete.Create(tag);
    }

    private IEnumerable<Message> Run(Portal portal, bool simple)
    {
        var schema = portal.Schema();
        var formats = schema == null ? "" : string.Join(",", schema.Payload.Fields.Select(f => f.FormatCode));
        Trace.Add($"{(simple ? "simple" : "extended")} {portal.Sql} [{formats}]");
        if (state == 'E' && portal.Sql is not ("rollback" or "commit"))
        {
            yield return Fail(simple, "25P02", "current transaction is aborted, commands ignored until end of transaction block");
            yield break;
        }

        switch (portal.Sql)
        {
            case "begin":
                state = 'T';
                yield return CommandComplete.Create("BEGIN");
                yield break;
            case "commit" or "rollback":
                yield return EndTransaction(portal.Sql);
                yield break;
            case "select 1/$1" or "select 1/0":
                yield return Fail(simple, "22012", "division by zero");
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
        var rows = new DataRowSerializer(schema.Payload.Fields, handlers);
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
