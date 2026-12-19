namespace FakeMail;

/// <summary>A request FakeMail cannot do: an address that is wrong, taken or unknown, an unreadable registry.</summary>
public sealed class MailException(string message) : Exception(message);
