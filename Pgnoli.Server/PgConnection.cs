using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Frontend;

namespace Pgnoli.Server;

/// <summary>Runs a connection including COPY adapters executed by the dispatcher. The host owns both pipes.</summary>
public static partial class PgConnection
{
    /// <summary>Read through EOF or Terminate and dispose the supplied dispatcher on every exit.</summary>
    public static async Task RunAsync(FrontendMessageReader reader, MessageDispatcher dispatcher,
        CancellationToken token = default)
    {
        await RunSessionAsync(reader, dispatcher, null, token).ConfigureAwait(false);
    }

    private static async Task RunSessionAsync(FrontendMessageReader reader, MessageDispatcher dispatcher,
        Message? initial, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(dispatcher);
        using var connection = Telemetry.Trace("pgnoli.connection");
        var start = Telemetry.Start(Telemetry.Lifetime);
        var counted = Telemetry.Active?.Enabled == true;
        if (counted) ChangeActive(1);
        try
        {
            using (dispatcher)
            {
                while ((initial ?? await reader.ReadAsync(token).ConfigureAwait(false)) is { } message)
                {
                    initial = null;
                    var action = await dispatcher.DispatchAsync(message, token).ConfigureAwait(false);
                    if (action == ProtocolAction.Terminate) break;
                    if (action is ProtocolAction.CopyIn or ProtocolAction.CopyOut)
                        throw new NotSupportedException("Manual COPY handoff requires a host loop. Supply a COPY adapter to run inside dispatch.");
                    reader.ExpectedResponse = dispatcher.ExpectedResponse ?? AuthenticationResponse.Password;
                }
            }
        }
        catch (Exception error)
        {
            connection.Fail(error);
            throw;
        }
        finally
        {
            if (counted) ChangeActive(-1);
            if (start != 0)
            {
                try { Telemetry.Lifetime?.Record(Telemetry.Seconds(start)); }
                catch (Exception) { }
            }
        }
    }

    private static void ChangeActive(long delta)
    {
        try { Telemetry.Active?.Add(delta); }
        catch (Exception) { }
    }
}
