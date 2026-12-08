namespace Publisher.Grounding;

// Only fixed messages and validated identifiers may enter this exception.
// Never wrap arbitrary subprocess output or arbitrary exception messages.
public sealed class PublisherOperatorException(string message) : IOException(message);
