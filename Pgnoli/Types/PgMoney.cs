namespace Pgnoli.Types;

/// <summary>Raw signed PostgreSQL money units. The scale depends on lc_monetary.</summary>
public readonly record struct PgMoney(long MinorUnits);
