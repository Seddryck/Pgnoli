using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Pgnoli.Messages
{
    public abstract class MessageException : PgnoliException
    {
        public MessageException(string message)
            : base(message) { }
    }

    public class MessageMismatchCodeException : MessageException
    {
        public MessageMismatchCodeException(Type MessageType, char expected, char actual)
            : base($"When reading a message of type '{MessageType.Name}', the expected code is '{expected}' but the code is '{actual}'.") { }
    }

    public class MessageUnexpectedCodeException : MessageException
    {
        internal MessageUnexpectedCodeException(string kind, int code)
            : base($"Unsupported {kind} code {code}.") { }

        public MessageUnexpectedCodeException(char code, byte[] bytes)
            : base($"A message with code '{code}' was decoded but this code can't be associated to a type of message. The content of the message was '{bytes}'") { }
    }

    public class MessageUnexpectedLengthException : MessageException
    {
        public MessageUnexpectedLengthException(Type MessageType, int expected, int actual)
            : base($"Invalid frame for {MessageType.Name}. Declared length {expected}, available bytes {actual}.") { }
    }

    public class MessageNotFullyConsumedException : MessageException
    {
        public MessageNotFullyConsumedException(Type MessageType, int unreadBytes)
            : base($"When reading a message of type '{MessageType.Name}', the buffer wasn't read until the end. '{unreadBytes}' were not read.") { }
    }
}
