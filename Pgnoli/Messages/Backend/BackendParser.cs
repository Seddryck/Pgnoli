using Pgnoli.Messages;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Pgnoli.Messages.Backend
{
    internal class BackendParser
    {
        private readonly IMessageContext Context;

        private Query.DataRowSerializer? rows;

        private Query.DataRowSerializer GetRowSerializer()
        {
            var fields = Context.FieldDescriptions;
            var settings = Context.TypeHandlerFactory;
            if (rows == null || !rows.Matches(fields, settings))
                rows = new Query.DataRowSerializer(fields, settings);
            return rows;
        }

        public BackendParser(IMessageContext context)
            => Context = context;

        public Message Parse(byte[] bytes)
        {
            var message = Decode(bytes);
            message.Read();
            return message;
        }

        protected Message Decode(byte[] bytes) 
        { 
            ArgumentNullException.ThrowIfNull(bytes);
            if (bytes.Length == 0)
                throw new BufferEmptyException();

            var code = (char)bytes[0];
            return code switch
            {
                Handshake.BackendKeyData.Code           => new Handshake.BackendKeyData(bytes),
                Handshake.ReadyForQuery.Code            => new Handshake.ReadyForQuery(bytes),
                Handshake.ParameterStatus.Code            => new Handshake.ParameterStatus(bytes),
                Authentication.Ok.Code                  => new MessageReader(bytes).ReadDiscriminator(1) switch
                {
                    0 => new Authentication.Ok(bytes),
                    3 => new Authentication.CleartextPassword(bytes),
                    5 => new Authentication.MD5Password(bytes),
                    int subtype => throw new MessageUnexpectedCodeException("authentication", subtype),
                },
                Query.ParameterDescription.Code         => new Query.ParameterDescription(bytes),
                Query.BindComplete.Code                 => new Query.BindComplete(bytes),
                Query.CloseComplete.Code                => new Query.CloseComplete(bytes),
                Query.CommandComplete.Code              => new Query.CommandComplete(bytes),
                Query.DataRow.Code                      => new Query.DataRow(bytes, GetRowSerializer()),
                Query.ErrorResponse.Code                => new Query.ErrorResponse(bytes),
                Query.EmptyQueryResponse.Code           => new Query.EmptyQueryResponse(bytes),
                Query.NoData.Code                       => new Query.NoData(bytes),
                Query.PortalSuspended.Code              => new Query.PortalSuspended(bytes),
                Query.ParseComplete.Code                => new Query.ParseComplete(bytes),
                Query.RowDescription.Code               => new Query.RowDescription(bytes, Context.TypeHandlerFactory.Registry),
                _ => throw new MessageUnexpectedCodeException(code, bytes),
            };
        }
    }
}
