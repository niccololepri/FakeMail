using System.Text.Json;

namespace FakeMail;

/// <summary>
/// The registry of a local mail service: which address lives in which folder. It is a folder
/// (<c>addresses/&lt;address&gt;.json</c>, one file per address so two programs never write the same file, and
/// <c>log.jsonl</c>) that every user of the machine opens by the same path. There is no process: <see cref="MailClient.Send"/>
/// does the delivery in the caller.
/// </summary>
public sealed class MailServer
{
    private readonly string _addresses;
    private readonly MailLog _log;

    public MailServer(string registryFolder, TimeProvider? time = null)
    {
        string registry = Path.GetFullPath(registryFolder);
        _addresses = Path.Combine(registry, "addresses");
        Directory.CreateDirectory(_addresses);
        _log = new MailLog(Path.Combine(registry, "log.jsonl"), time ?? TimeProvider.System);
    }

    /// <summary>
    /// The one registry of this PC: the folder in the environment variable <c>FAKEMAIL_HOME</c> when it is set (for tests),
    /// else <c>fakemail</c> in the user's application data folder.
    /// </summary>
    public static string DefaultRegistryFolder() =>
        Environment.GetEnvironmentVariable("FAKEMAIL_HOME") is { Length: > 0 } fromEnvironment
            ? fromEnvironment
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "fakemail");

    /// <summary>The debug log (may not exist yet).</summary>
    public string LogPath => _log.Path;

    /// <summary>
    /// Registers an address and makes its folders (<c>inbox/</c>, <c>outbox/</c>, <c>sent/</c>, <c>received/</c>).
    /// An address already taken, or a folder already used by another address, is refused and nothing is written.
    /// </summary>
    public Mailbox Register(string address, string folder)
    {
        string name = Mailbox.Normalize(address);
        string full = Path.GetFullPath(folder);
        if (File.Exists(FileOf(name)))
            throw new MailException($"The address {name} is already registered.");
        foreach (Mailbox other in List())
            if (string.Equals(other.Folder, full, FolderComparison))
                throw new MailException($"The folder {full} is already the mailbox of {other.Address}.");

        foreach (string part in new[] { "inbox", "outbox", "sent", "received" })
            Directory.CreateDirectory(Path.Combine(full, part));

        var mailbox = new Mailbox(name, full);
        string temp = Path.Combine(_addresses, $".tmp-{Guid.NewGuid():N}");
        File.WriteAllText(temp, JsonSerializer.Serialize(mailbox));
        try { File.Move(temp, FileOf(name)); }
        catch (IOException) when (File.Exists(FileOf(name)))
        {
            File.Delete(temp);
            throw new MailException($"The address {name} is already registered.");
        }
        _log.Write("registered", to: name, detail: full);
        return mailbox;
    }

    /// <summary>The mailbox of an address, or null when it is not registered.</summary>
    public Mailbox? Find(string address)
    {
        string path = FileOf(Mailbox.Normalize(address));
        return File.Exists(path) ? Read(path) : null;
    }

    /// <summary>Every registered address, in alphabetical order.</summary>
    public IReadOnlyList<Mailbox> List() =>
        Directory.GetFiles(_addresses, "*.json")
            .Where(file => !Path.GetFileName(file).StartsWith('.'))
            .Select(Read)
            .OrderBy(box => box.Address, StringComparer.Ordinal)
            .ToList();

    /// <summary>The client of a registered address; an unknown one is a <see cref="MailException"/>.</summary>
    public MailClient Client(string address)
    {
        Mailbox box = Find(address) ?? throw new MailException($"Unknown address {Mailbox.Normalize(address)}.");
        return new MailClient(this, box, _log);
    }

    private string FileOf(string normalizedAddress) => Path.Combine(_addresses, normalizedAddress + ".json");

    private static StringComparison FolderComparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    private static Mailbox Read(string file)
    {
        try
        {
            return JsonSerializer.Deserialize<Mailbox>(File.ReadAllText(file))
                   ?? throw new JsonException("empty");
        }
        catch (JsonException e)
        {
            throw new MailException($"The registry entry {file} cannot be read: {e.Message}");
        }
    }
}
