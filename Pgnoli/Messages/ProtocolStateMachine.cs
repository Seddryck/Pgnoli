using Pgnoli.Messages.Frontend.Copy;
using Pgnoli.Messages.Backend.Authentication;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Authentication;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.Messages;

public enum ProtocolPhase { Initial, Startup, Authentication, Ready, Extended, CopyIn, CopyOut, Terminated }

public enum ProtocolAction
{
    Ignore, NegotiateSsl, Authenticate, ExecuteQuery, ParseStatement, BindParameters,
    Describe, ExecutePortal, Close, Flush, Write, CopyIn, CopyOut, Terminate
}

/// <summary>Deliver Frames in order, even when the final action is Terminate.</summary>
public sealed class ProtocolTransition
{
    public ProtocolAction Action { get; }
    public IReadOnlyList<Message> Frames { get; }

    internal bool IsError => Frames.Count > 0 && Frames[0] is ErrorResponse;

    internal ProtocolTransition(ProtocolAction action, params Message[] frames)
    {
        Action = action;
        Frames = Array.AsReadOnly(frames);
        if (IsError)
            Telemetry.Error("protocol");
    }
}

/// <summary>Drive one connection serially. Resolve each dispatched request before receiving the next.</summary>
public sealed class ProtocolStateMachine : IDisposable
{
    private readonly ProtocolVersions versions;
    private ProtocolPhase phase;
    private Message? pending;

    public ProtocolStateMachine() : this(ProtocolVersions.V3_0) { }

    public ProtocolStateMachine(ProtocolVersions versions)
    {
        if (versions is not (ProtocolVersions.V3_0 or ProtocolVersions.V3_2 or ProtocolVersions.Both))
            throw new ArgumentOutOfRangeException(nameof(versions));
        this.versions = versions;
    }

    private short SelectMinor(Startup.StartupPayload request)
    {
        if (request.Major == 3)
        {
            if ((ushort)request.Minor >= 2 && versions != ProtocolVersions.V3_0) return 2;
            if (versions != ProtocolVersions.V3_2) return 0;
        }
        throw new NotSupportedException("Unsupported PostgreSQL protocol version.");
    }

    /// <summary>Apply to FrontendParser before decoding the next challenge reply.</summary>
    public AuthenticationResponse? ExpectedResponse { get; private set; }

    public FrontendDecodeContext DecodeContext => new(phase, ExpectedResponse ?? AuthenticationResponse.Password);

    /// <summary>Available from accepted Startup until termination. The machine owns its lifetime.</summary>
    public SessionContext? Session { get; private set; }

    public ProtocolTransition Receive(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!Telemetry.Tracing) return ReceiveCore(message);
        using var transition = Telemetry.Trace("pgnoli.receive", message);
        transition.Activity?.SetTag("phase", phase.ToString());
        transition.Activity?.SetTag("recovering", Session?.AwaitingSync == true);
        try
        {
            var step = ReceiveCore(message);
            transition.Activity?.SetTag("action", step.Action.ToString());
            if (step.IsError)
                transition.Fail();
            return step;
        }
        catch (Exception error)
        {
            transition.Fail(error);
            throw;
        }
    }

    private ProtocolTransition ReceiveCore(Message message)
    {
        if (phase == ProtocolPhase.Terminated)
            throw new ObjectDisposedException(nameof(ProtocolStateMachine));
        if (message is Terminate)
        {
            Dispose();
            return new(ProtocolAction.Terminate);
        }
        if (phase == ProtocolPhase.CopyIn)
            return message is Flush or Sync ? new(ProtocolAction.Ignore)
                : Fail(ErrorResponse.Error("08P01", "Unexpected message during COPY IN").Build());
        if (pending != null)
            throw new InvalidOperationException("Finish the dispatched request before receiving another.");

        return phase is ProtocolPhase.Ready or ProtocolPhase.Extended
            ? ReceiveCommand(message)
            : ReceiveHandshake(message);
    }

    private ProtocolTransition ReceiveHandshake(Message message)
    {
        if (phase == ProtocolPhase.Initial && message is SslRequest)
            return Dispatch(message, ProtocolAction.NegotiateSsl);
        if (phase is ProtocolPhase.Initial or ProtocolPhase.Startup && message is Startup startup)
        {
            var options = startup.Payload.Options.Keys.Where(name =>
                name.StartsWith("_pq_.", StringComparison.Ordinal)).ToArray();
            short minor;
            try
            {
                minor = SelectMinor(startup.Payload);
                Session = new SessionContext(startup, minor);
            }
            catch (NotSupportedException ex)
            {
                Dispose();
                return new(ProtocolAction.Terminate, ErrorResponse.Fatal("0A000", ex.Message).Build());
            }
            phase = ProtocolPhase.Authentication;
            pending = startup;
            if (startup.Payload.Minor == minor && options.Length == 0)
                return new(ProtocolAction.Authenticate);
            var negotiation = Backend.Handshake.NegotiateProtocolVersion.Message(0x00030000 + minor);
            foreach (var option in options)
                negotiation.WithOption(option);
            return new(ProtocolAction.Authenticate, negotiation.Build());
        }
        if (phase == ProtocolPhase.Authentication && (ExpectedResponse, message) is
            (AuthenticationResponse.Password, Password) or
            (AuthenticationResponse.GSSResponse, GSSResponse) or
            (AuthenticationResponse.SASLInitialResponse, SASLInitialResponse) or
            (AuthenticationResponse.SASLResponse, SASLResponse))
        {
            ExpectedResponse = null;
            return Dispatch(message, ProtocolAction.Authenticate);
        }
        return Violation();
    }

    private ProtocolTransition ReceiveCommand(Message message)
    {
        if (message is Sync)
        {
            Session!.Sync();
            return Ready();
        }
        // A client may still have queued upload frames after a server-side COPY error.
        if (message is CopyData or CopyDone or CopyFail)
            return new(ProtocolAction.Ignore);
        if (Session!.AwaitingSync)
            return new(ProtocolAction.Ignore);
        if (message is Flush)
            return new(ProtocolAction.Flush);
        if (message is Query)
        {
            Session.BeginSimpleQuery();
            return Dispatch(message, ProtocolAction.ExecuteQuery);
        }

        phase = ProtocolPhase.Extended;
        return ReceiveExtended(message, Session);
    }

    private ProtocolTransition ReceiveExtended(Message message, SessionContext session)
    {
        switch (message)
        {
            case Parse:
                return Dispatch(message, ProtocolAction.ParseStatement);
            case Bind bind:
                if (!session.HasStatement(bind.Payload.Source))
                    return Missing(false);
                return Dispatch(message, ProtocolAction.BindParameters);
            case Describe describe:
                var target = describe.Payload;
                bool portal = target.PortalType == PortalType.Portal;
                if (portal ? !session.HasPortal(target.Name) : !session.HasStatement(target.Name))
                    return Missing(portal);
                return Dispatch(message, ProtocolAction.Describe);
            case Execute execute:
                if (!session.HasPortal(execute.Payload.Name))
                    return Missing(true);
                session.BeginExecute(execute.Payload.Name);
                return Dispatch(message, ProtocolAction.ExecutePortal);
            case Close:
                return Dispatch(message, ProtocolAction.Close);
            default:
                return Violation();
        }
    }

    private ProtocolTransition Missing(bool portal) => ExtendedError(portal
        ? ErrorResponse.Error("34000", "Unknown portal").Build()
        : ErrorResponse.Error("26000", "Unknown prepared statement").Build());

    private ProtocolTransition Violation()
    {
        Dispose();
        return new(ProtocolAction.Terminate, ErrorResponse.Fatal("08P01", "Unexpected frontend message").Build());
    }

    private ProtocolTransition Dispatch(Message message, ProtocolAction action)
    {
        pending = message;
        return new(action);
    }

    /// <summary>Request a matching reply during authentication.</summary>
    public ProtocolTransition Challenge(Message challenge)
    {
        if (phase != ProtocolPhase.Authentication || pending == null)
            throw new InvalidOperationException("No authentication in progress.");
        ExpectedResponse = challenge switch
        {
            CleartextPassword or MD5Password => AuthenticationResponse.Password,
            GSS or SSPI or GSSContinue => AuthenticationResponse.GSSResponse,
            SASL => AuthenticationResponse.SASLInitialResponse,
            SASLContinue => AuthenticationResponse.SASLResponse,
            _ => throw new ArgumentException("Expected an authentication challenge.", nameof(challenge))
        };
        pending = null;
        return new(ProtocolAction.Write, challenge);
    }

    /// <summary>Insert host settings and key data between AuthenticationOk and ReadyForQuery.</summary>
    public ProtocolTransition AcceptAuthentication(params Message[] settings)
        => CompleteAuthentication(null, settings);

    internal ProtocolTransition CompleteAuthentication(SASLFinal? final, Message[] settings)
    {
        if (phase != ProtocolPhase.Authentication || pending == null)
            throw new InvalidOperationException("No authentication in progress.");
        if (final != null && pending is not (SASLInitialResponse or SASLResponse))
            throw new InvalidOperationException("Expected a SASL response.");
        if (settings.Any(m => m is not (Backend.Handshake.ParameterStatus or Backend.Handshake.BackendKeyData)))
            throw new ArgumentException("Expected ParameterStatus or BackendKeyData.", nameof(settings));
        if (Session!.ProtocolVersion.Minor == 0 && settings.OfType<Backend.Handshake.BackendKeyData>()
            .Any(data => data.Payload.Key.Length != 4))
            throw new ArgumentException("Protocol 3.0 requires a four-byte cancellation key.", nameof(settings));
        var frames = settings.Prepend<Message>(Ok.Create());
        return Ready((final == null ? frames : frames.Prepend(final)).ToArray());
    }

    /// <summary>Complete Parse with the schema and optional inferred parameter types.</summary>
    public ProtocolTransition Prepared(IEnumerable<FieldDescription> fields, IEnumerable<int>? parameterTypes = null)
    {
        if (pending is not Parse parse)
            throw new InvalidOperationException("No Parse in progress.");
        try { Session!.Prepare(parse, fields, parameterTypes); }
        catch (InvalidOperationException ex) { return Fail(ErrorResponse.Error("42P05", ex.Message).Build()); }
        return Finish(ParseComplete.Create());
    }

    /// <summary>Finish an operation after writing host results. For Query this ends the entire SQL string.</summary>
    public ProtocolTransition Succeed()
    {
        switch (pending)
        {
            case SslRequest:
                phase = ProtocolPhase.Startup;
                return Finish();
            case Startup or Password or GSSResponse or SASLInitialResponse or SASLResponse:
                return AcceptAuthentication();
            case Query when phase != ProtocolPhase.CopyIn && phase != ProtocolPhase.CopyOut:
                return Ready();
            case Parse:
                return Prepared(Array.Empty<FieldDescription>());
            case Bind bind:
                try { Session!.BindPortal(bind); }
                catch (InvalidOperationException ex) { return Fail(ErrorResponse.Error("42P03", ex.Message).Build()); }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
                {
                    return Fail(ErrorResponse.Error("08P01", ex.Message).Build());
                }
                return Finish(BindComplete.Create());
            case Close close:
                Session!.Close(close);
                return Finish(CloseComplete.Create());
            case Describe:
            case Execute when phase == ProtocolPhase.Extended:
                return Finish();
            default:
                throw new InvalidOperationException("No operation awaiting success.");
        }
    }

    public ProtocolTransition Suspend()
    {
        if (pending is not Execute execute || phase != ProtocolPhase.Extended || execute.Payload.MaxRowCount <= 0)
            throw new InvalidOperationException("Expected a row-limited Execute.");
        Session!.SuspendPortal(execute.Payload.Name);
        return Finish(PortalSuspended.Create());
    }

    /// <summary>Hand the pending Query or Execute to a COPY stream adapter.</summary>
    public ProtocolTransition BeginCopy(ProtocolAction direction)
    {
        if (direction is not (ProtocolAction.CopyIn or ProtocolAction.CopyOut))
            throw new ArgumentOutOfRangeException(nameof(direction));
        if (pending is not (Query or Execute) || phase is ProtocolPhase.CopyIn or ProtocolPhase.CopyOut)
            throw new InvalidOperationException("Expected Query or Execute.");
        phase = direction == ProtocolAction.CopyIn ? ProtocolPhase.CopyIn : ProtocolPhase.CopyOut;
        return new(direction);
    }

    /// <summary>After CopyDone, resume the original operation. Finish it with Succeed or Fail.</summary>
    public ProtocolTransition EndCopy()
    {
        if (phase is not (ProtocolPhase.CopyIn or ProtocolPhase.CopyOut))
            throw new InvalidOperationException("No COPY in progress.");
        phase = pending is Query ? ProtocolPhase.Ready : ProtocolPhase.Extended;
        return new(pending is Query ? ProtocolAction.ExecuteQuery : ProtocolAction.ExecutePortal);
    }

    /// <summary>Stop this operation, including any remaining simple statements or COPY stream.</summary>
    public ProtocolTransition Fail(ErrorResponse error)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (pending == null)
            throw new InvalidOperationException("No operation awaiting failure.");
        if (phase == ProtocolPhase.Authentication || pending is SslRequest || error.Payload.Severity is ErrorSeverity.Fatal or ErrorSeverity.Panic)
        {
            Dispose();
            return new(ProtocolAction.Terminate, error);
        }
        return pending is Query ? Ready(error) : ExtendedError(error);
    }

    private ProtocolTransition ExtendedError(ErrorResponse error)
    {
        phase = ProtocolPhase.Extended;
        Session!.ReportExtendedError();
        return Finish(error);
    }

    private ProtocolTransition Ready(params Message[] before)
    {
        if (pending is Query && Session!.Status == TransactionStatus.Idle)
            Session.ReportTransaction(TransactionStatus.Idle);
        phase = ProtocolPhase.Ready;
        return Finish(before.Append(Session!.Ready()).ToArray());
    }

    private ProtocolTransition Finish(params Message[] frames)
    {
        pending = null;
        return new(frames.Length == 0 ? ProtocolAction.Ignore : ProtocolAction.Write, frames);
    }

    public void Dispose()
    {
        phase = ProtocolPhase.Terminated;
        ExpectedResponse = null;
        pending = null;
        Session?.Dispose();
        Session = null;
    }
}
