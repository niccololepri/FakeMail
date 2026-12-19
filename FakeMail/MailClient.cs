namespace FakeMail;

/// <summary>A delivery waiting in an inbox: who sent it, its id (the name of its folder) and where it is.</summary>
public sealed record MailItem(string From, string Id, string Folder);

/// <summary>A delivery that could not be sent and stays in the outbox.</summary>
public sealed record SendFailure(string Id, string Reason);

/// <summary>What one <see cref="MailClient.Send"/> did: the ids delivered and those that stayed.</summary>
public sealed record SendResult(IReadOnlyList<string> Sent, IReadOnlyList<SendFailure> Failed);

/// <summary>
/// One address's side of the mail. Layout of its folder (a delivery is any folder; FakeMail never reads inside):
/// <c>outbox/&lt;to&gt;/&lt;id&gt;/</c> to send, <c>sent/&lt;to&gt;/&lt;id&gt;/</c> once sent,
/// <c>inbox/&lt;from&gt;/&lt;id&gt;/</c> arrived, <c>received/&lt;from&gt;/&lt;id&gt;/</c> once taken. Names starting with a dot are ignored.
/// </summary>
public sealed class MailClient
{
    private readonly MailServer _server;
    private readonly MailLog _log;

    internal MailClient(MailServer server, Mailbox mailbox, MailLog log)
    {
        _server = server;
        _log = log;
        Address = mailbox.Address;
        Folder = mailbox.Folder;
    }

    public string Address { get; }

    public string Folder { get; }

    /// <summary>The folder where the deliveries for <paramref name="to"/> are put to be sent (made if missing).</summary>
    public string OutboxFolder(string to)
    {
        string path = Path.Combine(Folder, "outbox", Mailbox.Normalize(to));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Puts a copy of the delivery folder <paramref name="source"/> in <c>outbox/&lt;to&gt;/&lt;its name&gt;/</c>, whole or not at all (under a dot
    /// name first). One already there is left as it is. Returns its id. The source is only read.
    /// </summary>
    public string Put(string to, string source)
    {
        string id = Path.GetFileName(Path.TrimEndingDirectorySeparator(source));
        string target = Path.Combine(OutboxFolder(to), id);
        if (Directory.Exists(target))
            return id;
        string temp = Path.Combine(OutboxFolder(to), ".tmp-" + id);
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        FolderCopy.Copy(source, temp);
        Directory.Move(temp, target);
        return id;
    }

    /// <summary>
    /// Sends every delivery in <c>outbox/&lt;to&gt;/</c>: it is copied whole into the inbox of <paramref name="to"/>
    /// (under a dot name first, so nobody reads it half done), then moved to <c>sent/&lt;to&gt;/</c>. A delivery already in that
    /// inbox counts as delivered (an interrupted send can be repeated). One that cannot be sent stays, is reported
    /// in <see cref="SendResult.Failed"/> and the others go on. An unknown <paramref name="to"/> is a <see cref="MailException"/>.
    /// </summary>
    public SendResult Send(string to)
    {
        Mailbox target = _server.Find(to) ?? throw new MailException($"Unknown address {Mailbox.Normalize(to)}.");
        var sent = new List<string>();
        var failed = new List<SendFailure>();
        string outbox = Path.Combine(Folder, "outbox", target.Address);
        foreach (string id in NamesIn(outbox))
        {
            try
            {
                Deliver(target, id);
                sent.Add(id);
                _log.Write("sent", Address, target.Address, id);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or MailException)
            {
                failed.Add(new SendFailure(id, e.Message));
                _log.Write("failed", Address, target.Address, id, e.Message);
            }
        }
        return new SendResult(sent, failed);
    }

    /// <summary>What is waiting in the inbox, by sender then id.</summary>
    public IReadOnlyList<MailItem> Inbox()
    {
        string inbox = Path.Combine(Folder, "inbox");
        return NamesIn(inbox)
            .SelectMany(from => NamesIn(Path.Combine(inbox, from))
                .Select(id => new MailItem(from, id, Path.Combine(inbox, from, id))))
            .ToList();
    }

    /// <summary>The item has been taken: it moves from <c>inbox/</c> to <c>received/&lt;from&gt;/</c>.</summary>
    public void MarkReceived(MailItem item)
    {
        string folder = Path.Combine(Folder, "received", item.From);
        Directory.CreateDirectory(folder);
        Directory.Move(item.Folder, FolderCopy.FreePath(folder, item.Id));
        _log.Write("received", item.From, Address, item.Id);
    }

    private void Deliver(Mailbox target, string id)
    {
        if (!Directory.Exists(target.Folder))
            throw new MailException($"The mailbox of {target.Address} is not reachable: {target.Folder} does not exist.");

        string source = Path.Combine(Folder, "outbox", target.Address, id);
        string theirs = Path.Combine(target.Folder, "inbox", Address);
        string arrived = Path.Combine(theirs, id);
        if (!Directory.Exists(arrived))
        {
            Directory.CreateDirectory(theirs);
            string temp = Path.Combine(theirs, ".tmp-" + id);
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            FolderCopy.Copy(source, temp);
            Directory.Move(temp, arrived);
        }

        string sentFolder = Path.Combine(Folder, "sent", target.Address);
        Directory.CreateDirectory(sentFolder);
        Directory.Move(source, FolderCopy.FreePath(sentFolder, id));
    }

    private static IEnumerable<string> NamesIn(string folder) =>
        !Directory.Exists(folder)
            ? []
            : Directory.GetDirectories(folder)
                .Select(path => Path.GetFileName(path))
                .Where(name => !name.StartsWith('.'))
                .Order(StringComparer.Ordinal);
}
