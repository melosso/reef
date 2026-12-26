namespace Reef.Core.Messaging.Exceptions;

public sealed class MessageBrokerException(string message, Exception? inner = null) : Exception(message, inner);
