using Pgnoli.Messages;

namespace Pgnoli.Handlers;

/// <summary>Ordered backend output for a single session. Await each operation before starting the next.</summary>
public interface IMessageOutput
{
    /// <summary>Queue one message. The implementation may flush to bound buffering.</summary>
    ValueTask WriteAsync(Message message, CancellationToken cancellationToken = default);

    /// <summary>Deliver pending output without adding protocol messages.</summary>
    ValueTask FlushAsync(CancellationToken cancellationToken = default);
}
