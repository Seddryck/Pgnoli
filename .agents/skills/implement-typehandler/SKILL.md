---
name: implement-typehandler
description: Implement or correct a PostgreSQL value mapping in Pgnoli. Use for CLR types, OIDs, text and binary encodings, registry selection and DataRow field tests. Use implement-message for whole protocol frames.
---

# Implement a type handler

## Specify one field

Identify the PostgreSQL type, OID, type size, modifier, CLR representation and requested formats. Check [PostgreSQL’s type catalog](https://github.com/postgres/postgres/blob/REL_17_STABLE/src/include/catalog/pg_type.dat) and the type’s send and receive functions for the target version. Compare them with `Pgnoli/Types/PgTypes` and [PgTypeRegistry](../../../Pgnoli/Types/PgTypeRegistry.cs). A metadata class alone does not register a handler.

For example, PostgreSQL `uuid` uses OID 2950 and a 16-byte binary value. Compare the catalog with [Uuid.cs](../../../Pgnoli/Types/PgTypes/Uuid.cs) and its `Register<Guid>` entry. For `00112233-4455-6677-8899-aabbccddeeff`, test the following field encodings independently.

| Format | Four-byte length | Payload |
| --- | --- | --- |
| Text | `00000024` | The 36 ASCII characters including hyphens |
| Binary | `00000010` | `00112233445566778899aabbccddeeff` in hex |

The [PostgreSQL UUID implementation](https://github.com/postgres/postgres/blob/REL_17_STABLE/src/backend/utils/adt/uuid.c) preserves this byte order. A byte-for-byte test catches accidental reversal of the first three groups when converting a .NET `Guid`.

## Encode and register

- For built-in text formats, implement `Convert` and `Parse` on [`BaseTextTypeHandler<T>`](../../../Pgnoli/Types/TypeHandlers/Text/BaseTextTypeHandler.cs). The base writes the UTF-8 byte length and text without a terminator. Use invariant formatting where required and the supplied `IDateStyle` for style-dependent values.
- For [`BaseBinaryTypeHandler<T>`](../../../Pgnoli/Types/TypeHandlers/Binary/BaseBinaryTypeHandler.cs), `GetBytes` returns the payload only. The base prefixes its length on write. In `Read(ref Buffer)`, consume the length, validate it and read exactly that many bytes. Use big-endian buffer operations for network integers. Reuse an existing numeric base only when the physical representation matches.
- Register a built-in once in `PgTypeRegistry` using `Register<T>`. Supply factories for supported formats and `null` for the others. If the CLR type already has a default, use `defaultForClr: false` for an additional OID. For a consumer extension, use the public `ITypeHandler` contract and a caller-owned registry. Pass the same registry to `RowDescription.Using` and `TypeHandlerFactory`.
- [DataRowSerializer](../../../Pgnoli/Messages/Backend/Query/DataRowSerializer.cs) reuses handlers and handles SQL NULL with length -1. A non-null field carries one four-byte length excluding the prefix. Keep handlers reusable across rows. A zero-length value is distinct from NULL.

## Test selection and bytes separately

1. Add NUnit fixtures in `Pgnoli.Testing/Types/TypeHandlers/Text` or `Binary` for each supported format. Check writes against independently derived bytes and reads against literal inputs. Assert the buffer stops at the next field. Cover invalid lengths, truncation and relevant boundary values. Use exact decimal literals when testing decimal precision.
2. Extend [RegistryTest](../../../Pgnoli.Testing/Types/RegistryTest.cs), including its explicit built-in OID list when applicable. Check selection by OID and format, CLR defaults, metadata and `NotSupportedException` for unimplemented formats.
3. Exercise the public row path in [DataRowSerializerTest](../../../Pgnoli.ConsumerTests/DataRowSerializerTest.cs). Reuse one serializer for multiple rows. Include NULL, an empty value if valid, and a following column with a known value to expose alignment errors.

Run the new handler fixture first. These commands exercise the integer example and the registry and row contracts. Substitute the actual fixture and an installed target runtime.

```sh
dotnet test Pgnoli.Testing -f net8.0 --filter "FullyQualifiedName~IntTypeHandlerTest"
dotnet test Pgnoli.Testing -f net8.0 --filter "FullyQualifiedName~RegistryTest"
dotnet test Pgnoli.ConsumerTests -f net8.0 --filter "FullyQualifiedName~DataRowSerializerTest"
```

## Update the reference

Trace a registration such as int4 from `PgTypeRegistry.Register<int>` through
[CompatibilityTest.Samples and ProbeType](../../../Pgnoli.Testing/CompatibilityTest.cs)
to the OID 23 row. Supply an example CLR value, PostgreSQL name and value-specific
limits. Verify text and binary reads and writes independently in handler tests,
including rejected formats. Update the [type guide](../../../docs/types.md)
with the CLR default or explicit field, OID and the relevant `types-matrix.md#oid-N`
link. Add public [extension examples](../../../docs/extensions.md) where applicable.

Run `dotnet test Pgnoli.Testing -f net8.0 --filter FullyQualifiedName~CompatibilityTest`,
then [build an unreleased archive and check snippets and links](../../../CONTRIBUTING.md#verify-protocol-documentation).
Inspect all four operations and evidence in the type row. Keep generated data
out of commits. Explain briefly if the change has no documentation impact.

Report the OID, CLR mapping, supported formats, compatibility impact, tests run and any untested paths.
