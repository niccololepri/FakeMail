using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FakeMail;

/// <summary>
/// The debug log of a mail server: one JSON line per event in <c>log.jsonl</c> of the registry folder
/// (<c>time</c>, <c>event</c>, <c>from</c>, <c>to</c>, <c>id</c>, <c>detail</c>). Best effort: a log that cannot be
/// written never stops a delivery that was made.
/// </summary>
internal sealed class MailLog(string path, TimeProvider time)
{
    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public string Path { get; } = path;

    public void Write(string kind, string? from = null, string? to = null, string? id = null, string? detail = null)
    {
        var line = new { time = time.GetUtcNow().ToString("O"), @event = kind, from, to, id, detail };
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(line, Options) + "\n");
        try
        {
            using var stream = new FileStream(Path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            stream.Write(bytes);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
