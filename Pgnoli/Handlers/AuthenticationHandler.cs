using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Authentication;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Handshake;

namespace Pgnoli.Handlers;

public class StartupHandler
{
    /// <summary>The host writes the unframed negotiation reply and handles any transport upgrade.</summary>
    public virtual ValueTask NegotiateSslAsync(SslRequest request, CancellationToken token)
        => throw new NotSupportedException("Handle SSL negotiation in the transport or override NegotiateSslAsync.");

    /// <summary>Return an error to reject startup before invoking authentication.</summary>
    public virtual ValueTask<ErrorResponse?> StartAsync(SessionContext session, Startup request, CancellationToken token)
        => default;
}

public class AuthenticationHandler
{
    /// <summary>Called with Startup and each subsequent challenge reply. The default denies access.</summary>
    public virtual ValueTask<AuthenticationResult> AuthenticateAsync(SessionContext session, Message request,
        CancellationToken token)
        => new(AuthenticationResult.Reject(ErrorResponse.Fatal("28000", "Authentication required").Build()));
}

public sealed class AuthenticationResult
{
    private readonly Func<ProtocolStateMachine, ProtocolTransition> apply;
    private AuthenticationResult(Func<ProtocolStateMachine, ProtocolTransition> apply) => this.apply = apply;
    internal ProtocolTransition Apply(ProtocolStateMachine protocol) => apply(protocol);

    public static AuthenticationResult Reject(ErrorResponse error) => new(p => p.Fail(error));
    public static AuthenticationResult Challenge(Message message) => new(p => p.Challenge(message));
    public static AuthenticationResult Accept(params Message[] settings) => new(p => p.AcceptAuthentication(settings));
    public static AuthenticationResult AcceptSasl(SASLFinal final, params Message[] settings)
        => new(p => p.CompleteAuthentication(final, settings));
}
