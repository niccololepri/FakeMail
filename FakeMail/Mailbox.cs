namespace FakeMail;

/// <summary>One registered address and the folder that holds its mail (<c>inbox/</c>, <c>outbox/</c>, <c>sent/</c>, <c>received/</c>).</summary>
public sealed record Mailbox(string Address, string Folder)
{
    /// <summary>
    /// The one spelling of an address: lower case, dot-separated names of 1–63 letters, digits, <c>-</c> or <c>_</c>
    /// (no <c>-</c> at either end), at most 253 characters in all. Anything else is a <see cref="MailException"/>.
    /// Such a name is a valid folder name and host name on every system.
    /// </summary>
    public static string Normalize(string address)
    {
        string text = (address ?? "").Trim().ToLowerInvariant();
        if (text.Length == 0 || text.Length > 253)
            throw new MailException($"'{address}' is not a valid address: it needs 1 to 253 characters.");
        foreach (string name in text.Split('.'))
        {
            bool fine = name.Length is >= 1 and <= 63
                && name.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_')
                && name[0] != '-' && name[^1] != '-';
            if (!fine)
                throw new MailException($"'{address}' is not a valid address: use names of letters, digits, '-' and '_' separated by dots (for example bob.local).");
        }
        return text;
    }
}
