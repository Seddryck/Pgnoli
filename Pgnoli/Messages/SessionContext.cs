using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.Messages;

public enum TransactionStatus { Idle, InTransaction, FailedTransaction }

/// <summary>Protocol state for one connection. Process messages in order and dispose on disconnect.</summary>
public sealed class SessionContext : IMessageContext, IDisposable
{
    private readonly Dictionary<string, PreparedStatement> statements = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Portal> portals = new(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, string>? startupParameters;
    private readonly Version protocolVersion;
    private string? dateStyle;
    private TypeHandlerFactory? handlers;
    private FieldDescription[] fields = Array.Empty<FieldDescription>();
    private DataRowSerializer? rows;
    private TransactionStatus status;
    private bool awaitingSync;

    /// <summary>Pass the agreed minor version if negotiation lowered the client's request.</summary>
    public SessionContext(Startup message, short? negotiatedMinor = null, PgTypeRegistry? registry = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        var startup = message.Payload;
        startupParameters = startup.Options;
        var minor = negotiatedMinor ?? startup.Minor;
        if (startup.Major != 3 || minor < 0 || minor > (ushort)startup.Minor)
            throw new NotSupportedException("Expected a negotiated 3.x version within the client's request.");
        protocolVersion = new Version(startup.Major, minor);
        var options = new Dictionary<string, string>(startup.Options, StringComparer.OrdinalIgnoreCase);
        if (options.TryGetValue("client_encoding", out var encoding)
            && !encoding.Equals("UTF8", StringComparison.OrdinalIgnoreCase)
            && !encoding.Equals("UTF-8", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("Only UTF8 client encoding is supported.");
        if (options.TryGetValue("IntervalStyle", out var interval)
            && !interval.Equals("postgres", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("Only postgres IntervalStyle is supported.");
        dateStyle = options.GetValueOrDefault("DateStyle", "ISO, YMD");
        handlers = new TypeHandlerFactory(ParseStyle(dateStyle), registry ?? new PgTypeRegistry());
    }

    public Version ProtocolVersion { get { CheckOpen(); return protocolVersion; } }
    public string ClientEncoding { get { CheckOpen(); return "UTF8"; } }
    public string DateStyle => dateStyle ?? throw new ObjectDisposedException(nameof(SessionContext));
    public IReadOnlyDictionary<string, string> StartupParameters
        => startupParameters ?? throw new ObjectDisposedException(nameof(SessionContext));
    public TypeHandlerFactory TypeHandlerFactory => handlers ?? throw new ObjectDisposedException(nameof(SessionContext));
    public PgTypeRegistry Registry => TypeHandlerFactory.Registry;
    public FieldDescription[] FieldDescriptions { get { CheckOpen(); return fields.ToArray(); } }
    public TransactionStatus Status { get { CheckOpen(); return status; } }
    public bool AwaitingSync { get { CheckOpen(); return awaitingSync; } }

    private static IDateStyle ParseStyle(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Split(',').Any(string.IsNullOrWhiteSpace) || value.Count(c => c == ',') > 1)
            throw new NotSupportedException($"Unsupported DateStyle '{value}'.");
        try { return new DateStyleFactory().Instantiate(value); }
        catch (NotImplementedException ex) { throw new NotSupportedException($"Unsupported DateStyle '{value}'.", ex); }
    }

    public void SetDateStyle(string value)
    {
        CheckOpen();
        handlers = new TypeHandlerFactory(ParseStyle(value), Registry);
        dateStyle = value;
        rows = null;
    }

    /// <summary>Select the current result schema and obtain a serializer for the current settings.</summary>
    public DataRowSerializer UseRows(IEnumerable<FieldDescription> schema)
    {
        CheckOpen();
        var next = schema.ToArray();
        if (rows == null || !rows.Matches(next, TypeHandlerFactory))
        {
            rows = new DataRowSerializer(next, TypeHandlerFactory);
            fields = next;
        }
        return rows;
    }

    /// <summary>Report the host's transaction state. Idle ends the transaction and releases its portals.</summary>
    public void ReportTransaction(TransactionStatus current)
    {
        CheckOpen();
        if (!Enum.IsDefined(current))
            throw new ArgumentOutOfRangeException(nameof(current));
        status = current;
        if (current == TransactionStatus.Idle)
            portals.Clear();
    }

    public ReadyForQuery Ready()
    {
        CheckDispatch();
        return ReadyForQuery.Create(status switch
        {
            TransactionStatus.Idle => 'I',
            TransactionStatus.InTransaction => 'T',
            TransactionStatus.FailedTransaction => 'E',
            _ => throw new InvalidOperationException()
        });
    }

    /// <summary>Enter discard-until-Sync mode independently of the transaction outcome.</summary>
    public void ReportExtendedError()
    {
        CheckOpen();
        awaitingSync = true;
    }

    /// <summary>Finish an extended cycle. Outside a transaction block this ends the implicit transaction.</summary>
    public void Sync()
    {
        CheckOpen();
        awaitingSync = false;
        if (status == TransactionStatus.Idle)
            portals.Clear();
    }

    /// <summary>Invalidate both unnamed objects before running a simple Query.</summary>
    public void BeginSimpleQuery()
    {
        CheckDispatch();
        statements.Remove(string.Empty);
        portals.Remove(string.Empty);
    }

    /// <summary>Record a successful Parse. Supply resolved OIDs when the host infers parameter types.</summary>
    public PreparedStatement Prepare(Parse message, IEnumerable<FieldDescription> results,
        IEnumerable<int>? resolvedParameterTypes = null)
    {
        CheckDispatch();
        ArgumentNullException.ThrowIfNull(message);
        var parse = message.Payload;
        if (parse.Name.Length != 0 && statements.ContainsKey(parse.Name))
            throw new InvalidOperationException($"Statement '{parse.Name}' already exists.");
        var statement = new PreparedStatement(parse, results, resolvedParameterTypes);
        statements[parse.Name] = statement;
        return statement;
    }

    internal bool HasStatement(string name) => statements.ContainsKey(name);
    internal bool HasPortal(string name) => portals.ContainsKey(name);

    public PreparedStatement GetStatement(string name)
    {
        CheckOpen();
        return statements[name];
    }

    public Portal BindPortal(Bind message)
    {
        CheckDispatch();
        ArgumentNullException.ThrowIfNull(message);
        var bind = message.Payload;
        var statement = GetStatement(bind.Source);
        if (bind.Destination.Length != 0 && portals.ContainsKey(bind.Destination))
            throw new InvalidOperationException($"Portal '{bind.Destination}' already exists.");
        var portal = new Portal(statement, bind);
        portals[bind.Destination] = portal;
        return portal;
    }

    public Portal GetPortal(string name)
    {
        CheckOpen();
        return portals[name];
    }

    public Portal BeginExecute(string name)
    {
        CheckDispatch();
        var portal = GetPortal(name);
        portal.IsSuspended = false;
        return portal;
    }

    public void SuspendPortal(string name)
    {
        CheckDispatch();
        GetPortal(name).IsSuspended = true;
    }

    public void Close(Close message)
    {
        CheckDispatch();
        ArgumentNullException.ThrowIfNull(message);
        var close = message.Payload;
        if (close.PortalType == PortalType.Portal)
            portals.Remove(close.Name);
        else if (statements.Remove(close.Name, out var statement))
        {
            foreach (var pair in portals)
                if (pair.Value.Statement == statement)
                    portals.Remove(pair.Key);
        }
    }

    private void CheckOpen() => _ = TypeHandlerFactory;

    private void CheckDispatch()
    {
        if (AwaitingSync)
            throw new InvalidOperationException("Discard extended query input until Sync.");
    }

    public void Dispose()
    {
        statements.Clear();
        portals.Clear();
        startupParameters = null;
        fields = Array.Empty<FieldDescription>();
        handlers = null;
        rows = null;
        dateStyle = null;
    }
}
