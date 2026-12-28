using F = Pgnoli.Messages.Frontend.Copy;
using B = Pgnoli.Messages.Backend.Copy;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text.Json;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend;
using Pgnoli.Messages.Backend.Authentication;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Authentication;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types;
using Pgnoli.Types.PgTypes;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.Testing;

public sealed class CompatibilityTest : IMessageContext
{
    public FieldDescription[] FieldDescriptions { get; } = { FieldDescription.Int("n", EncodingFormat.Text) };
    public TypeHandlerFactory TypeHandlerFactory { get; } = new(new IsoYMD());

    [Test]
    public void ApplicationOidsStayLocalToTheRegistry()
    {
        var local = new PgTypeRegistry();
        local.RegisterEnum(51010, new Dictionary<DayOfWeek, string> { [DayOfWeek.Monday] = "mon" });
        local.RegisterDomain(51011, 51010);
        var type = local.RegisterComposite(51012, 51011);
        foreach (var format in new[] { EncodingFormat.Text, EncodingFormat.Binary })
        {
            var field = new FieldDescription("v", 0, 0, type, format);
            Assert.Throws<KeyNotFoundException>(() => TypeHandlerFactory.Instantiate(field));
            var rows = new DataRowSerializer(new[] { field }, new TypeHandlerFactory(new IsoYMD(), local));
            var bytes = rows.Build(new PgComposite(51012, DayOfWeek.Monday)).GetBytes();
            var value = (PgComposite)rows.Read(bytes).Payload.Values.Single()!;
            Assert.That(value.Values.Single(), Is.EqualTo(DayOfWeek.Monday));
        }
    }

    // Complete, independent frames.
    private IEnumerable<(Message Value, string Hex)> Frames()
    {
        yield return (CancelRequest.Create(1, 2), "0000001004D2162E0000000100000002");
        yield return (SslRequest.Create(), "0000000804D2162F");
        yield return (GSSENCRequest.Create(), "0000000804D21630");
        yield return (Startup.Message("u", "d").Build(), "0000001B0003000075736572007500646174616261736500640000");
        yield return (Password.Create("x"), "70000000067800");
        yield return (Query.Create("SELECT 42"), "510000000E53454C45435420343200");
        yield return (Parse.Sql("SELECT $1, $2").WithParameterType(23).WithParameterType(0).Build(),
            "500000001D0053454C4543542024312C2024320000020000001700000000");
        yield return (Bind.UnnamedPortal.WithParameter(EncodingFormat.Text, new byte[] { 52, 50 }).Build(),
            "420000001400000000000100000002343200010000");
        yield return (Describe.UnnamedPortal.Build(), "44000000065000");
        yield return (Execute.UnnamedPortal(0).Build(), "45000000090000000000");
        yield return (Flush.Create(), "4800000004");
        yield return (Close.UnnamedPortal.Build(), "43000000065000");
        var text = new CopyFormat(EncodingFormat.Text, EncodingFormat.Text);
        var binary = new CopyFormat(EncodingFormat.Binary, EncodingFormat.Binary);
        var data = new byte[] { 0, 255 };
        yield return (F.CopyData.Message(data).Build(), "640000000600FF");
        yield return (F.CopyDone.Message.Build(), "6300000004");
        yield return (F.CopyFail.Message("é").Build(), "6600000007C3A900");
        yield return (B.CopyData.Message(data).Build(), "640000000600FF");
        yield return (B.CopyDone.Message.Build(), "6300000004");
        yield return (B.CopyInResponse.Message(text).Build(), "47000000090000010000");
        yield return (B.CopyOutResponse.Message(binary).Build(), "48000000090100010001");
        yield return (B.CopyBothResponse.Message(binary).Build(), "57000000090100010001");
        yield return (Sync.Create(), "5300000004");
        yield return (Terminate.Create(), "5800000004");
        yield return (KerberosV5.Create(), "520000000800000002");
        yield return (GSS.Create(), "520000000800000007");
        yield return (GSSContinue.Create(new byte[] { 0, 255 }), "520000000A0000000800FF");
        yield return (SSPI.Create(), "520000000800000009");
        yield return (SASL.Create("X", "Y"), "520000000D0000000A5800590000");
        yield return (SASLContinue.Create(new byte[] { 0, 255 }), "520000000A0000000B00FF");
        yield return (SASLFinal.Create(new byte[] { 0, 255 }), "520000000A0000000C00FF");
        yield return (GSSResponse.Create(new byte[] { 0, 255 }), "700000000600FF");
        yield return (SASLInitialResponse.Create("X", new byte[] { 0, 255 }), "700000000C58000000000200FF");
        yield return (SASLResponse.Create(new byte[] { 0, 255 }), "700000000600FF");
        yield return (Ok.Create(), "520000000800000000");
        yield return (CleartextPassword.Create(), "520000000800000003");
        yield return (MD5Password.Create(new byte[] { 1, 2, 3, 4 }), "520000000C0000000501020304");
        yield return (NegotiateProtocolVersion.Message(0x00030000).WithOption("_pq_.x").Build(),
            "760000001300030000000000015F70715F2E7800");
        yield return (BackendKeyData.Create(1, 2), "4B0000000C0000000100000002");
        yield return (ParameterStatus.Create("client_encoding", "UTF8"), "5300000019636C69656E745F656E636F64696E67005554463800");
        yield return (ReadyForQuery.Create('I'), "5A0000000549");
        yield return (EmptyQueryResponse.Create(), "4900000004");
        yield return (ParseComplete.Create(), "3100000004");
        yield return (BindComplete.Create(), "3200000004");
        yield return (CloseComplete.Create(), "3300000004");
        yield return (new ParameterDescription.ParameterDescriptionBuilder().With(23).Build(), "740000000A000100000017");
        yield return (NoData.Create(), "6E00000004");
        yield return (RowDescription.Message.With(FieldDescriptions[0]).Build(), "540000001A00016E00000000000000000000170004000000000000");
        yield return (new DataRowSerializer(FieldDescriptions, TypeHandlerFactory).Build(42), "440000000C0001000000023432");
        yield return (PortalSuspended.Create(), "7300000004");
        yield return (CommandComplete.Create("BEGIN"), "430000000A424547494E00");
        yield return (ErrorResponse.Error("0A000", "x").Build(), "4500000016534552524F5200433041303030004D780000");
    }

    private object[] ProbeMessages()
    {
        var variable = Convert.FromHexString("0102030405");
        Assert.That(CancelRequest.Create(1, variable).GetBytes(),
            Is.EqualTo(Convert.FromHexString("0000001104D2162E000000010102030405")));
        Assert.That(BackendKeyData.Create(1, variable).GetBytes(),
            Is.EqualTo(Convert.FromHexString("4B0000000D000000010102030405")));
        var frames = Frames().ToArray();
        var concrete = typeof(Message).Assembly.GetExportedTypes()
            .Where(t => !t.IsAbstract && typeof(Message).IsAssignableFrom(t));
        Assert.That(frames.Select(f => f.Value.GetType()), Is.EquivalentTo(concrete));
        var inventory = PgMessageRegistry.BuiltIns.ToDictionary(entry => entry.MessageType);
        Assert.That(inventory.Keys, Is.EquivalentTo(concrete));
        var result = new List<object>();
        foreach (var (value, hex) in frames)
        {
            var type = value.GetType();
            var registration = inventory[type];
            var direction = registration.Direction.ToString();
            Assert.That(direction, Is.EqualTo(type.Namespace!.Split('.')[2]));
            var bytes = Convert.FromHexString(hex);
            Assert.That(MessageSerializer.Serialize(value), Is.EqualTo(bytes), type.Name);
            var parser = new FrontendParser
            {
                ExpectedResponse = value switch
                {
                    GSSResponse => AuthenticationResponse.GSSResponse,
                    SASLInitialResponse => AuthenticationResponse.SASLInitialResponse,
                    SASLResponse => AuthenticationResponse.SASLResponse,
                    _ => AuthenticationResponse.Password
                }
            };
            var parsed = direction == "Frontend"
                ? parser.Parse(bytes, 0, out _)
                : new BackendParser(this).Parse(bytes);
            Assert.That(parsed.GetType(), Is.EqualTo(type));
            Assert.That(MessageSerializer.Serialize(parsed), Is.EqualTo(bytes));
            if (direction == "Frontend")
            {
                var sequence = new System.Buffers.ReadOnlySequence<byte>(bytes);
                Assert.That(parser.TryParse(sequence, out var snapshot, out var consumed), Is.True);
                Assert.That(consumed, Is.EqualTo(bytes.Length));
                Assert.That(snapshot, Is.TypeOf(type));
                Assert.That(MessageSerializer.Serialize(snapshot!), Is.EqualTo(bytes));
            }

            Assert.That(registration.Tag, Is.EqualTo((value as CodeMessage)?.MessageType));
            if (registration.Discriminator is int discriminator)
                Assert.That(discriminator, Is.EqualTo(System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(
                    bytes.AsSpan(registration.Tag.HasValue ? 5 : 4))));
            if (registration.Tag == 'p')
                Assert.That(registration.Response, Is.EqualTo(parser.ExpectedResponse));
            string code = registration.Tag?.ToString() ?? registration.Discriminator!.Value.ToString("X8");
            if (code == "R")
                code += "/" + registration.Discriminator;
            result.Add(new { name = type.Name, symbol = type.FullName, direction, code, hex,
                parse = "public",
                write = "public", evidence = "wire fixture" });
        }
        return result.ToArray();
    }

    private const string IdentifierLimit = "Explicit OID. Numeric uint text only. No symbolic name resolution.";

    private static readonly Dictionary<int, (string Name, object Example, string Limitation)> Samples = new()
    {
        [16] = ("bool", true, ""),
        [17] = ("bytea", new byte[] { 0, 92, 255 }, "Hex output, hex or escape input in text"),
        [18] = ("char", 'x', "Single-byte internal char, not bpchar (1042)"),
        [19] = ("name", "sample", "Up to 63 UTF-8 bytes, no NUL"),
        [20] = ("int8", 42L, ""),
        [21] = ("int2", (short)42, ""),
        [23] = ("int4", 42, ""),
        [25] = ("text", "abc", ""),
        [114] = ("json", new PgJson("{\"n\":42}"), ""),
        [142] = ("xml", new PgXml("<x/>"), ""),
        [650] = ("cidr", new PgCidr(IPAddress.Parse("2001:db8::"), 32), "Host bits must be zero"),
        [700] = ("float4", 1.5f, ""),
        [701] = ("float8", 1.5d, ""),
        [774] = ("macaddr8", new PgMacaddr8(PhysicalAddress.Parse("0011223344556677")), ""),
        [829] = ("macaddr", new PgMacaddr(PhysicalAddress.Parse("00112233AABB")), ""),
        [869] = ("inet", new PgInet(IPAddress.Parse("192.0.2.1"), 24), ""),
        [1042] = ("bpchar", 'x', "CLR char for character(1), string for other widths. Text and binary writes reject NUL"),
        [1043] = ("varchar", "abc", ""),
        [1082] = ("date", new DateOnly(2000, 1, 1), ""),
        [1083] = ("time", new TimeOnly(12, 0), ""),
        [1114] = ("timestamp", new DateTime(2000, 1, 1), ""),
        [1184] = ("timestamptz", new DateTimeOffset(2000, 1, 1, 12, 0, 0, TimeSpan.Zero), "Original zone is not preserved in binary"),
        [1186] = ("interval", new PgInterval(-14, 3, -1), "PgInterval preserves months. TimeSpan rejects calendar months."),
        [1266] = ("timetz", new DateTimeOffset(2000, 1, 1, 12, 0, 0, TimeSpan.FromMinutes(330)), "Explicit offset required. Only time and offset are encoded"),
        [1560] = ("bit", new PgBit("101"), "Exact length when specified"),
        [1562] = ("varbit", new PgVarbit("100000001"), "Maximum length when specified"),
        [1700] = ("numeric", 42.12345m, "Limited to System.Decimal range and precision"),
        [790] = ("money", new PgMoney(-123456), "Signed minor units. Text requires C-locale currency with two fractional digits."),
        [26] = ("oid", uint.MaxValue, "Unsigned 32-bit value. Decimal digits only in text."),
        [24] = ("regproc", uint.MaxValue, IdentifierLimit),
        [2202] = ("regprocedure", uint.MaxValue, IdentifierLimit),
        [2203] = ("regoper", uint.MaxValue, IdentifierLimit),
        [2204] = ("regoperator", uint.MaxValue, IdentifierLimit),
        [2205] = ("regclass", uint.MaxValue, IdentifierLimit),
        [2206] = ("regtype", uint.MaxValue, IdentifierLimit),
        [3734] = ("regconfig", uint.MaxValue, IdentifierLimit),
        [3769] = ("regdictionary", uint.MaxValue, IdentifierLimit),
        [4089] = ("regnamespace", uint.MaxValue, IdentifierLimit),
        [4096] = ("regrole", uint.MaxValue, IdentifierLimit),
        [4191] = ("regcollation", uint.MaxValue, IdentifierLimit),
        [2950] = ("uuid", Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"), "Canonical hyphenated text"),
        [600] = ("point", new PgPoint(1, -2), "Canonical text. Double precision."),
        [601] = ("lseg", new PgLineSegment(new PgPoint(1, -2), new PgPoint(0, 3)), "Canonical text. Double precision."),
        [602] = ("path", new PgPath(new[] { new PgPoint(1, -2), new PgPoint(0, 3) }, false), "Canonical text. At least one point."),
        [603] = ("box", new PgBox(new PgPoint(1, 3), new PgPoint(0, -2)), "Canonical text. Double precision."),
        [604] = ("polygon", new PgPolygon(new[] { new PgPoint(1, -2), new PgPoint(0, 3), new PgPoint(1, 3) }), "Canonical text. At least one point."),
        [628] = ("line", new PgLine(1, -2, 3), "Canonical text. Double precision."),
        [718] = ("circle", new PgCircle(new PgPoint(1, -2), 3), "Canonical text. Double precision."),
        [3904] = ("int4range", new PgRange(23, 1, null), "Explicit subtype OID 23. No normalization."),
        [4451] = ("int4multirange", new PgMultirange(23, new[] { new PgRange(23, 1, null) }), "Explicit range OID 3904. No merging."),
        [3906] = ("numrange", new PgRange(1700, 1.25m, null), "Explicit subtype OID 1700. No normalization."),
        [4532] = ("nummultirange", new PgMultirange(1700, new[] { new PgRange(1700, 1.25m, null) }), "Explicit range OID 3906. No merging."),
        [3908] = ("tsrange", new PgRange(1114, new DateTime(2000, 1, 1), null), "Explicit subtype OID 1114. No normalization."),
        [4533] = ("tsmultirange", new PgMultirange(1114, new[] { new PgRange(1114, new DateTime(2000, 1, 1), null) }), "Explicit range OID 3908. No merging."),
        [3910] = ("tstzrange", new PgRange(1184, new DateTimeOffset(2000, 1, 1, 12, 0, 0, TimeSpan.Zero), null), "Explicit subtype OID 1184. No normalization."),
        [4534] = ("tstzmultirange", new PgMultirange(1184, new[] { new PgRange(1184, new DateTimeOffset(2000, 1, 1, 12, 0, 0, TimeSpan.Zero), null) }), "Explicit range OID 3910. No merging."),
        [3912] = ("daterange", new PgRange(1082, new DateOnly(2000, 1, 1), null), "Explicit subtype OID 1082. No normalization."),
        [4535] = ("datemultirange", new PgMultirange(1082, new[] { new PgRange(1082, new DateOnly(2000, 1, 1), null) }), "Explicit range OID 3912. No merging."),
        [3926] = ("int8range", new PgRange(20, 1L, null), "Explicit subtype OID 20. No normalization."),
        [4536] = ("int8multirange", new PgMultirange(20, new[] { new PgRange(20, 1L, null) }), "Explicit range OID 3926. No merging."),
        [3614] = ("tsvector", new PgTsVector(new PgTsLexeme("cat", new PgTsPosition(2, 'A'))),
            "Sorted unique lexemes. Up to 256 increasing positions per lexeme."),
        [3615] = ("tsquery", new PgTsQuery(new PgTsQuery.Term("cat", PgTsWeights.A, true)),
            "Structured query trees up to 256 levels. No dictionary processing or execution."),
        [4072] = ("jsonpath", new PgJsonPath("$.items[*]"), "Binary version 1. Rejects blank text and NUL. No syntax checking or evaluation."),
        [3802] = ("jsonb", new PgJsonb("{\"n\":42}"), "Binary version 1"),
    };

    private static void AssertDecoded(object sample, object? decoded, int oid, EncodingFormat format)
    {
        if (sample is PgTsVector vector)
        {
            var actual = (PgTsVector)decoded!;
            Assert.That(actual.Lexemes.Select(l => l.Text), Is.EqualTo(vector.Lexemes.Select(l => l.Text)));
            Assert.That(actual.Lexemes.Select(l => l.Positions), Is.EqualTo(vector.Lexemes.Select(l => l.Positions)));
        }
        else if (sample is PgArray expected)
        {
            var actual = (PgArray)decoded!;
            Assert.That(actual.ElementOid, Is.EqualTo(expected.ElementOid));
            Assert.That(actual.Dimensions, Is.EqualTo(expected.Dimensions));
            Assert.That(actual.LowerBounds, Is.EqualTo(expected.LowerBounds));
            Assert.That(actual.Values, Is.EqualTo(expected.Values), $"{oid} {format}");
        }
        else
            Assert.That(decoded, Is.EqualTo(sample), $"{oid} {format}");
    }

    private object ProbeType(PgTypeRegistry.Mapping mapping)
    {
        var oid = mapping.Type.DataTypeObjectId;
        var array = mapping.Type as PgArrayType;
        var (name, sample, limitation) = Samples[array?.ElementType.DataTypeObjectId ?? oid];
        if (array != null)
        {
            name += "[]";
            if (oid == 1014)
                sample = "ab"; // Unspecified bpchar width uses strings.
            if (oid == 1020)
                limitation = "Semicolon-delimited text. " + limitation;
            sample = new PgArray(array.ElementType.DataTypeObjectId, new[] { 2 }, new object?[] { sample, null });
            limitation = $"Explicit element OID {array.ElementType.DataTypeObjectId}. Up to six dimensions. {limitation}".TrimEnd();
        }
        Assert.That(sample.GetType(), Is.EqualTo(mapping.Clr));
        object Probe(EncodingFormat format, bool registered)
        {
            var field = new FieldDescription("v", 0, 0, mapping.Type, format);
            if (!registered)
            {
                Assert.Throws<NotSupportedException>(() => TypeHandlerFactory.Instantiate(field));
                return new { read = false, write = false, evidence = "rejected" };
            }
            var rows = new DataRowSerializer(new[] { field }, TypeHandlerFactory);
            var bytes = rows.Build(sample).GetBytes();
            var decoded = rows.Read(bytes).Payload.Values.Single();
            AssertDecoded(sample, decoded, oid, format);
            if (oid == 1186)
            {
                var duration = new DataRowSerializer(new[] { FieldDescription.Interval("v", format) }, TypeHandlerFactory);
                Assert.Throws<InvalidCastException>(() => duration.Read(bytes));
            }
            return new { read = true, write = true, evidence = "round trip" };
        }
        return new { oid, name, clr = mapping.Clr.FullName, size = mapping.Type.DataTypeSize,
            modifier = mapping.Type.TypeModifier, limitation,
            isDefault = mapping.Type is not (PgArrayType or PgRangeType or PgMultirangeType) && TypeHandlerFactory.Registry.GetDefault(mapping.Clr).DataTypeObjectId == oid,
            text = Probe(EncodingFormat.Text, mapping.Text != null),
            binary = Probe(EncodingFormat.Binary, mapping.Binary != null) };
    }

    [Test]
    public void ExtendedErrorIsReadableBeforeSyncAndLeavesReadinessForNextRead()
    {
        var parser = new BackendParser(this);
        var error = Convert.FromHexString("4500000016534552524F5200433232303132004D780000");
        var failed = Convert.FromHexString("5A0000000545");
        Assert.That(parser.TryParse(error, out var message, out int used), Is.True);
        Assert.That(((ErrorResponse)message!).Payload.SqlState, Is.EqualTo("22012"));
        Assert.That(used, Is.EqualTo(error.Length));

        var queued = error.Concat(failed).ToArray();
        Assert.That(parser.Parse(queued, 0, out int offset), Is.TypeOf<ErrorResponse>());
        Assert.That(parser.Parse(queued, offset, out _).GetBytes(), Is.EqualTo(failed));
    }

    [Test]
    public void EmptySelectRetainsItsCount()
    {
        var bytes = Convert.FromHexString("430000000D53454C454354203000");
        Assert.That(CommandComplete.Create("SELECT", 0UL).GetBytes(), Is.EqualTo(bytes));
        var parsed = (CommandComplete)new BackendParser(this).Parse(bytes);
        Assert.That(parsed.Payload.AffectedRows, Is.EqualTo(0UL));
    }

    [Test]
    public void VerifyInventory()
    {
        var messages = ProbeMessages();
        var registrations = TypeHandlerFactory.Registry.Registrations.ToArray();
        Assert.That(registrations.Where(m => m.Type is not PgArrayType).Select(m => m.Type.DataTypeObjectId), Is.EquivalentTo(Samples.Keys));
        var types = registrations.Select(ProbeType).ToArray();
        if (Environment.GetEnvironmentVariable("PGNOLI_EVIDENCE") is { } folder)
        {
            Directory.CreateDirectory(folder);
            var target = typeof(CompatibilityTest).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()!
                .FrameworkName.Split('=')[1].TrimStart('v');
            var evidence = new { messages, types, runtime = Environment.Version.Major };
            File.WriteAllText(Path.Combine(folder, $"net{target}.json"), JsonSerializer.Serialize(evidence));
        }
    }
}
