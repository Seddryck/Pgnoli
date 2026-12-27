using System.Collections.Concurrent;
using System.Security.Cryptography;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Frontend.Handshake;

namespace Pgnoli.Handlers;

/// <summary>Share one registry across the connections served by a host.</summary>
public sealed class QueryCancellationRegistry
{
    private readonly ConcurrentDictionary<int, Registration> sessions = new();

    internal Registration Register()
    {
        while (true)
        {
            var id = RandomNumberGenerator.GetInt32(1, int.MaxValue);
            var registration = new Registration(this, id);
            if (sessions.TryAdd(id, registration)) return registration;
        }
    }

    /// <summary>Signal only the operation observed for this request. Never reply on the cancel connection.</summary>
    public void Cancel(CancelRequest request)
    {
        if (sessions.TryGetValue(request.Payload.ProcessId, out var registration))
            registration.Cancel(request);
    }

    internal sealed class Registration : IDisposable
    {
        private readonly QueryCancellationRegistry registry;
        private readonly int id;
        private readonly byte[] key = RandomNumberGenerator.GetBytes(4);
        private Operation? active;

        // Keep the source alive until both the execution and any concurrent Cancel have returned.
        private sealed class Operation
        {
            private int owners = 1;
            internal readonly CancellationTokenSource Source;
            internal Operation(CancellationToken connection)
                => Source = CancellationTokenSource.CreateLinkedTokenSource(connection);

            internal void Release()
            {
                if (Interlocked.Decrement(ref owners) == 0) Source.Dispose();
            }

            internal void Signal()
            {
                if (Interlocked.CompareExchange(ref owners, 2, 1) != 1) return;
                try { Source.Cancel(); }
                finally { Release(); }
            }
        }

        internal Registration(QueryCancellationRegistry registry, int id)
            => (this.registry, this.id) = (registry, id);

        internal BackendKeyData KeyData => BackendKeyData.Create(id,
            System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(key));

        internal CancellationTokenSource Begin(CancellationToken connection)
        {
            var operation = new Operation(connection);
            Volatile.Write(ref active, operation);
            return operation.Source;
        }

        internal void End() => Interlocked.Exchange(ref active, null)?.Release();

        internal void Cancel(CancelRequest request)
        {
            var operation = Volatile.Read(ref active);
            if (operation == null || !CryptographicOperations.FixedTimeEquals(key, request.GetBytes().AsSpan(12)))
                return;
            operation.Signal();
        }

        public void Dispose()
        {
            registry.sessions.TryRemove(id, out _);
            End();
        }
    }
}
