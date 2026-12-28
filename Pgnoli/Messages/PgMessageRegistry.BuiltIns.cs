using Pgnoli.Messages.Frontend;
using F = Pgnoli.Messages.Frontend;
using B = Pgnoli.Messages.Backend;

namespace Pgnoli.Messages;

public sealed partial class PgMessageRegistry
{
    private void Standard<T>(MessageDirection direction, char? tag, Decoder<T> decode,
        int? discriminator = null, AuthenticationResponse? response = null) where T : Message
        => Add(new(direction, tag, typeof(T), discriminator, response), decode);

    private void LoadBuiltIns()
    {
        const MessageDirection Frontend = MessageDirection.Frontend;
        const MessageDirection Backend = MessageDirection.Backend;
        Standard(Frontend, null, static (bytes, _) => new F.Handshake.CancelRequest(bytes), F.Handshake.CancelRequest.RequestCode);
        Standard(Frontend, null, static (bytes, _) => new F.Handshake.SslRequest(bytes), F.Handshake.SslRequest.RequestCode);
        Standard(Frontend, null, static (bytes, _) => new F.Handshake.GSSENCRequest(bytes), F.Handshake.GSSENCRequest.RequestCode);
        Standard(Frontend, null, static (bytes, _) => new F.Handshake.Startup(bytes), 0x00030000);
        Standard(Frontend, F.Authentication.Password.Code, static (bytes, _) => new F.Authentication.Password(bytes), response: AuthenticationResponse.Password);
        Standard(Frontend, F.Authentication.Password.Code, static (bytes, _) => new F.Authentication.GSSResponse(bytes), response: AuthenticationResponse.GSSResponse);
        Standard(Frontend, F.Authentication.Password.Code, static (bytes, _) => new F.Authentication.SASLInitialResponse(bytes), response: AuthenticationResponse.SASLInitialResponse);
        Standard(Frontend, F.Authentication.Password.Code, static (bytes, _) => new F.Authentication.SASLResponse(bytes), response: AuthenticationResponse.SASLResponse);
        Standard(Frontend, F.Copy.CopyData.Code, static (bytes, _) => new F.Copy.CopyData(bytes));
        Standard(Frontend, F.Copy.CopyDone.Code, static (bytes, _) => new F.Copy.CopyDone(bytes));
        Standard(Frontend, F.Copy.CopyFail.Code, static (bytes, _) => new F.Copy.CopyFail(bytes));
        Standard(Frontend, F.Query.Bind.Code, static (bytes, _) => new F.Query.Bind(bytes));
        Standard(Frontend, F.Query.Close.Code, static (bytes, _) => new F.Query.Close(bytes));
        Standard(Frontend, F.Query.Describe.Code, static (bytes, _) => new F.Query.Describe(bytes));
        Standard(Frontend, F.Query.Execute.Code, static (bytes, _) => new F.Query.Execute(bytes));
        Standard(Frontend, F.Query.Parse.Code, static (bytes, _) => new F.Query.Parse(bytes));
        Standard(Frontend, F.Query.Flush.Code, static (bytes, _) => new F.Query.Flush(bytes));
        Standard(Frontend, F.Query.Sync.Code, static (bytes, _) => new F.Query.Sync(bytes));
        Standard(Frontend, F.Query.Query.Code, static (bytes, _) => new F.Query.Query(bytes));
        Standard(Frontend, F.Handshake.Terminate.Code, static (bytes, _) => new F.Handshake.Terminate(bytes));
        Standard(Backend, B.Handshake.BackendKeyData.Code, static (bytes, _) => new B.Handshake.BackendKeyData(bytes));
        Standard(Backend, B.Handshake.NegotiateProtocolVersion.Code, static (bytes, _) => new B.Handshake.NegotiateProtocolVersion(bytes));
        Standard(Backend, B.Handshake.ReadyForQuery.Code, static (bytes, _) => new B.Handshake.ReadyForQuery(bytes));
        Standard(Backend, B.Handshake.ParameterStatus.Code, static (bytes, _) => new B.Handshake.ParameterStatus(bytes));
        Standard(Backend, B.Authentication.Ok.Code, static (bytes, _) => new B.Authentication.Ok(bytes), 0);
        Standard(Backend, B.Authentication.Ok.Code, static (bytes, _) => new B.Authentication.CleartextPassword(bytes), 3);
        Standard(Backend, B.Authentication.Ok.Code, static (bytes, _) => new B.Authentication.MD5Password(bytes), 5);
        Standard(Backend, B.Authentication.Ok.Code, static (bytes, _) => new B.Authentication.KerberosV5(bytes), 2);
        Standard(Backend, B.Authentication.Ok.Code, static (bytes, _) => new B.Authentication.GSS(bytes), 7);
        Standard(Backend, B.Authentication.Ok.Code, static (bytes, _) => new B.Authentication.GSSContinue(bytes), 8);
        Standard(Backend, B.Authentication.Ok.Code, static (bytes, _) => new B.Authentication.SSPI(bytes), 9);
        Standard(Backend, B.Authentication.Ok.Code, static (bytes, _) => new B.Authentication.SASL(bytes), 10);
        Standard(Backend, B.Authentication.Ok.Code, static (bytes, _) => new B.Authentication.SASLContinue(bytes), 11);
        Standard(Backend, B.Authentication.Ok.Code, static (bytes, _) => new B.Authentication.SASLFinal(bytes), 12);
        Standard(Backend, B.Query.ParameterDescription.Code, static (bytes, _) => new B.Query.ParameterDescription(bytes));
        Standard(Backend, B.Copy.CopyData.Code, static (bytes, _) => new B.Copy.CopyData(bytes));
        Standard(Backend, B.Copy.CopyDone.Code, static (bytes, _) => new B.Copy.CopyDone(bytes));
        Standard(Backend, B.Copy.CopyInResponse.Code, static (bytes, _) => new B.Copy.CopyInResponse(bytes));
        Standard(Backend, B.Copy.CopyOutResponse.Code, static (bytes, _) => new B.Copy.CopyOutResponse(bytes));
        Standard(Backend, B.Copy.CopyBothResponse.Code, static (bytes, _) => new B.Copy.CopyBothResponse(bytes));
        Standard(Backend, B.Query.BindComplete.Code, static (bytes, _) => new B.Query.BindComplete(bytes));
        Standard(Backend, B.Query.CloseComplete.Code, static (bytes, _) => new B.Query.CloseComplete(bytes));
        Standard(Backend, B.Query.CommandComplete.Code, static (bytes, _) => new B.Query.CommandComplete(bytes));
        Standard(Backend, B.Query.DataRow.Code, static (bytes, parser) => new B.Query.DataRow(bytes, parser!.GetRowSerializer()));
        Standard(Backend, B.Query.ErrorResponse.Code, static (bytes, _) => new B.Query.ErrorResponse(bytes));
        Standard(Backend, B.Query.EmptyQueryResponse.Code, static (bytes, _) => new B.Query.EmptyQueryResponse(bytes));
        Standard(Backend, B.Query.NoData.Code, static (bytes, _) => new B.Query.NoData(bytes));
        Standard(Backend, B.Query.PortalSuspended.Code, static (bytes, _) => new B.Query.PortalSuspended(bytes));
        Standard(Backend, B.Query.ParseComplete.Code, static (bytes, _) => new B.Query.ParseComplete(bytes));
        Standard(Backend, B.Query.RowDescription.Code, static (bytes, parser) => new B.Query.RowDescription(bytes, parser!.Context.TypeHandlerFactory.Registry));
    }
}
