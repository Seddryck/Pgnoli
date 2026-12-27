using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;

namespace Pgnoli.Server;

public sealed class PgResultBuilder
{
    private readonly PgResponseWriter response;
    private readonly RowDescription.RowDescriptionBuilder schema;

    internal PgResultBuilder(PgResponseWriter response)
    {
        this.response = response;
        schema = RowDescription.Using(response.Session.Registry);
    }

    public PgResultBuilder With<T>(string name, EncodingFormat format = EncodingFormat.Text)
    {
        schema.With(Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T), name, format);
        return this;
    }

    public PgResultBuilder With(FieldDescription field)
    {
        schema.With(field);
        return this;
    }

    public ValueTask<PgResultSet> BeginAsync(CancellationToken token = default)
        => response.BeginAsync(schema.Build(), token);
}

public sealed class PgProjection<T>
{
    private readonly List<Func<T, object?>> columns = new();
    internal PgResultBuilder Schema { get; }
    internal PgProjection(PgResultBuilder schema) => Schema = schema;

    public PgProjection<T> Column<TValue>(string name, Func<T, TValue> select, EncodingFormat format = EncodingFormat.Text)
    {
        Schema.With<TValue>(name, format);
        columns.Add(item => select(item));
        return this;
    }

    public PgProjection<T> Column<TValue>(FieldDescription field, Func<T, TValue> select)
    {
        Schema.With(field);
        columns.Add(item => select(item));
        return this;
    }

    internal object?[] Values(T item) => columns.Select(column => column(item)).ToArray();
}

/// <summary>Disposal never commits. Complete or suspend explicitly after the final awaited row.</summary>
public sealed class PgResultSet : IAsyncDisposable
{
    private readonly PgResponseWriter response;
    private readonly DataRowSerializer rows;
    private bool open = true;
    public ulong RowsWritten { get; private set; }

    internal PgResultSet(PgResponseWriter response, DataRowSerializer rows)
        => (this.response, this.rows) = (response, rows);

    private void CheckOpen()
    {
        if (!open)
            throw new InvalidOperationException("The result has ended or a write is pending.");
    }

    public async ValueTask WriteRowAsync(CancellationToken token, params object?[] values)
    {
        CheckOpen();
        open = false;
        token.ThrowIfCancellationRequested();
        if (response.Limit > 0 && RowsWritten >= (ulong)response.Limit)
            throw new InvalidOperationException("Execute row limit exceeded.");
        await response.WriteAsync(rows.Build(values), token);
        RowsWritten++;
        open = true;
    }

    public ValueTask CompleteAsync(CancellationToken token = default)
    {
        CheckOpen();
        open = false;
        return response.FinishAsync(RowsWritten, false, token);
    }

    public ValueTask SuspendAsync(CancellationToken token = default)
    {
        CheckOpen();
        if (response.Limit <= 0 || RowsWritten != (ulong)response.Limit)
            throw new InvalidOperationException("Suspension requires a filled, row-limited Execute.");
        open = false;
        return response.FinishAsync(RowsWritten, true, token);
    }

    internal void End() => open = false;

    public ValueTask DisposeAsync()
    {
        End();
        return default;
    }
}
