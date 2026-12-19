# FakeMail

A local, folder-based mail simulator for testing. It runs on one PC, with no server and no network, so you can try programs that
send folders to each other before a real transport exists.

A registry of **addresses** (`bob.local`), each tied to a folder with an `outbox`, `sent`, `inbox` and `received`, and a `Send`
that copies folders from one address's outbox to another's inbox. It is not SMTP and does not speak any mail protocol.

## Install

```
dotnet add package FakeMail
```

.NET 10, no dependencies.

## Use

```csharp
var server = new MailServer("/home/me/.fakemail");          // the registry, one for the whole PC
server.Register("alice.local", "/home/me/mail/alice");      // makes inbox/ outbox/ sent/ received/
server.Register("bob.local",   "/home/me/mail/bob");

var alice = server.Client("alice.local");
alice.Put("bob.local", "/some/folder");                     // copies it to <alice>/outbox/bob.local/<id>/
alice.Send("bob.local");                                    // → <bob>/inbox/alice.local/<id>/, copy kept in <alice>/sent/bob.local/<id>/

var bob = server.Client("bob.local");
foreach (var item in bob.Inbox())                           // item.From, item.Id, item.Folder
    bob.MarkReceived(item);                                 // → <bob>/received/alice.local/<id>/
```

`MailServer.DefaultRegistryFolder()` is the folder in the environment variable `FAKEMAIL_HOME` when set (handy in tests), else
`fakemail` in the user's application data folder.

## Contract

| Rule | Why |
|---|---|
| A delivery is any folder, named by its id; FakeMail never reads inside | it knows nothing about what you send |
| The registry is a folder every user of the PC opens: `addresses/<address>.json` (one file per address) + `log.jsonl` | two programs never write the same file; a duplicate address is refused by the rename |
| One mailbox folder per address: `outbox/<to>/<id>`, `sent/<to>/<id>`, `inbox/<from>/<id>`, `received/<from>/<id>` | the inbox is by sender, so two senders may use the same delivery id |
| `Send(to)` copies to `inbox/<me>/.tmp-<id>`, renames it, then moves the original to `sent/` | a reader never sees half a delivery; an interrupted send can be repeated |
| A delivery already in the receiver's inbox counts as delivered | sending twice is safe |
| One delivery failing (unreachable mailbox) stays in the outbox and is listed in `SendResult.Failed`; the others go on | one bad mailbox does not stop the rest |
| An unknown address throws `MailException` | |
| Names starting with a dot are ignored when listing or sending | they are temporary names |
| An address is lower case, dot-separated names of letters, digits, `-`, `_` (each ≤ 63, total ≤ 253): `Mailbox.Normalize` | valid as a folder and host name on every system, no case clashes |
| The log (`registered`, `sent`, `failed`, `received`) is best effort | a delivery made is never undone by a log that cannot be written |

## Pitfalls

- The same id sent twice to one address keeps both in the sender's `sent/` (`id`, `id-2`); the receiver's inbox keeps only the first.
- The copy between two mailboxes is a plain copy, so mailboxes may be on different volumes. Moves happen only inside one mailbox.
- There is no unregister yet. Deleting a mailbox folder makes sends to it fail with `not reachable`.

## Develop

```
dotnet test FakeMail.slnx
dotnet pack FakeMail/FakeMail.csproj -c Release
```

## License

MIT
