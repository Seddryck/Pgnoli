using System.Collections.ObjectModel;
using Pgnoli.Messages.Frontend.Query;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Pgnoli.Messages.Frontend.Handshake
{
    public class Startup : Message
    {
        public StartupPayload Payload { get; private set; }

        internal Startup(ReadOnlySpan<byte> bytes)
            : base(bytes) { }

        internal Startup(StartupPayload payload)
            : base() { Payload = payload; }

        protected internal override void WritePayload(Buffer buffer)
            => StartupCodec.Write(Payload, buffer);

        protected internal override void ReadPayload(Buffer buffer)
            => Payload = StartupCodec.Read(buffer);

        public static StartupBuilder Message(string user, string db) => new(user, db);
        public static StartupBuilder Message(string version, string user, string db) => new(version, user, db);

        public record struct StartupPayload(short Major, short Minor, IReadOnlyDictionary<string, string> Options)
        { }

        public class StartupBuilder : IMessageBuilder<Startup>
        {
            private readonly Dictionary<string, string> options = new();
            private readonly short major, minor;

            internal StartupBuilder(string user, string db)
                : this("3.0", user, db) { }

            internal StartupBuilder(string version, string user, string db)
            {
                (major, minor) = (short.Parse(version.Split('.')[0]), short.Parse(version.Split('.')[1]));
                options.Add("user", user);
                options.Add("database", db);
            }

            public StartupBuilder WithOption(string key, string value)
            {
                options.Add(key, value);
                return this;
            }

            public Startup Build()
            {
                var msg = new Startup(new StartupPayload(major, minor,
                    new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(options))));
                msg.Write();
                return msg;
            }
        }
    }
}
