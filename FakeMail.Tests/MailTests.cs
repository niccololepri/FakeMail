using System.Text.Json;

namespace FakeMail.Tests;

public sealed class MailTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fakemail-" + Guid.NewGuid().ToString("N"));
    private readonly MailServer _server;

    public MailTests()
    {
        Directory.CreateDirectory(_root);
        _server = new MailServer(Path.Combine(_root, "registry"));
    }

    public void Dispose() => Directory.Delete(_root, true);

    private string Home(string name) => Path.Combine(_root, name);

    private MailClient Join(string address)
    {
        _server.Register(address, Home(address));
        return _server.Client(address);
    }

    [Fact]
    public void Put_copies_a_folder_into_the_outbox_once_and_leaves_the_source()
    {
        var alice = Join("alice.local");
        string source = Path.Combine(_root, "somewhere", "d1");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "a.txt"), "one");

        Assert.Equal("d1", alice.Put("Bob.Local", source));
        File.WriteAllText(Path.Combine(source, "a.txt"), "two");
        alice.Put("bob.local", source);

        Assert.Equal("two", File.ReadAllText(Path.Combine(source, "a.txt")));
        Assert.Equal("one", File.ReadAllText(Path.Combine(alice.Folder, "outbox", "bob.local", "d1", "a.txt")));
        Assert.Single(Directory.GetDirectories(Path.Combine(alice.Folder, "outbox", "bob.local")));
    }

    private static string Put(MailClient from, string to, string id, string file = "a.txt", string text = "hello")
    {
        string folder = Path.Combine(from.OutboxFolder(to), id);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, file), text);
        return folder;
    }

    private string[] LogEvents() =>
        File.ReadAllLines(_server.LogPath)
            .Select(line => JsonDocument.Parse(line).RootElement.GetProperty("event").GetString()!)
            .ToArray();

    [Fact]
    public void Register_makes_the_four_folders_and_lists_the_address()
    {
        var box = _server.Register("Bob.Local", Home("bob"));

        Assert.Equal("bob.local", box.Address);
        foreach (string part in new[] { "inbox", "outbox", "sent", "received" })
            Assert.True(Directory.Exists(Path.Combine(Home("bob"), part)));
        Assert.Equal(["bob.local"], _server.List().Select(b => b.Address));
        Assert.Equal(Path.GetFullPath(Home("bob")), _server.Find("BOB.local")!.Folder);
    }

    [Fact]
    public void Register_refuses_a_taken_address_and_a_taken_folder_and_writes_nothing()
    {
        _server.Register("bob.local", Home("bob"));

        var sameAddress = Assert.Throws<MailException>(() => _server.Register("bob.local", Home("other")));
        var sameFolder = Assert.Throws<MailException>(() => _server.Register("carl.local", Home("bob")));

        Assert.Contains("already registered", sameAddress.Message);
        Assert.Contains("already the mailbox of bob.local", sameFolder.Message);
        Assert.False(Directory.Exists(Home("other")));
        Assert.Single(_server.List());
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("bob/local")]
    [InlineData("bob..local")]
    [InlineData("-bob.local")]
    [InlineData("bob space")]
    [InlineData("bob@local")]
    public void Register_refuses_an_invalid_address(string address)
    {
        Assert.Throws<MailException>(() => _server.Register(address, Home("x")));
        Assert.False(Directory.Exists(Home("x")));
    }

    [Fact]
    public void A_second_server_on_the_same_registry_sees_the_addresses()
    {
        _server.Register("bob.local", Home("bob"));

        var other = new MailServer(Path.Combine(_root, "registry"));

        Assert.Equal(["bob.local"], other.List().Select(b => b.Address));
    }

    [Fact]
    public void Send_copies_the_delivery_whole_to_the_inbox_by_sender_and_keeps_it_in_sent()
    {
        var alice = Join("alice.local");
        var bob = Join("bob.local");
        string folder = Put(alice, "bob.local", "d1");
        Directory.CreateDirectory(Path.Combine(folder, "blobs"));
        File.WriteAllBytes(Path.Combine(folder, "blobs", "x.bin"), [0, 1, 2, 255]);

        var result = alice.Send("bob.local");

        Assert.Equal(["d1"], result.Sent);
        Assert.Empty(result.Failed);
        string arrived = Path.Combine(bob.Folder, "inbox", "alice.local", "d1");
        Assert.Equal("hello", File.ReadAllText(Path.Combine(arrived, "a.txt")));
        Assert.Equal(new byte[] { 0, 1, 2, 255 }, File.ReadAllBytes(Path.Combine(arrived, "blobs", "x.bin")));
        Assert.False(Directory.Exists(folder));
        Assert.True(File.Exists(Path.Combine(alice.Folder, "sent", "bob.local", "d1", "a.txt")));
        Assert.Equal(["registered", "registered", "sent"], LogEvents());
    }

    [Fact]
    public void Send_sends_only_what_is_for_that_address()
    {
        var alice = Join("alice.local");
        var bob = Join("bob.local");
        var carl = Join("carl.local");
        Put(alice, "bob.local", "for-bob");
        Put(alice, "carl.local", "for-carl");

        alice.Send("bob.local");

        Assert.Single(bob.Inbox());
        Assert.Empty(carl.Inbox());
        Assert.True(Directory.Exists(Path.Combine(alice.Folder, "outbox", "carl.local", "for-carl")));
    }

    [Fact]
    public void Two_senders_with_the_same_delivery_id_do_not_collide()
    {
        var alice = Join("alice.local");
        var carl = Join("carl.local");
        var bob = Join("bob.local");
        Put(alice, "bob.local", "0007", text: "from alice");
        Put(carl, "bob.local", "0007", text: "from carl");

        alice.Send("bob.local");
        carl.Send("bob.local");

        var items = bob.Inbox();
        Assert.Equal(["alice.local", "carl.local"], items.Select(i => i.From));
        Assert.Equal("from alice", File.ReadAllText(Path.Combine(items[0].Folder, "a.txt")));
        Assert.Equal("from carl", File.ReadAllText(Path.Combine(items[1].Folder, "a.txt")));
    }

    [Fact]
    public void Send_to_an_unknown_address_throws_and_keeps_the_outbox()
    {
        var alice = Join("alice.local");
        Put(alice, "ghost.local", "d1");

        Assert.Throws<MailException>(() => alice.Send("ghost.local"));

        Assert.True(Directory.Exists(Path.Combine(alice.Folder, "outbox", "ghost.local", "d1")));
    }

    [Fact]
    public void Send_to_a_mailbox_whose_folder_is_gone_reports_it_and_keeps_the_delivery()
    {
        var alice = Join("alice.local");
        var bob = Join("bob.local");
        Put(alice, "bob.local", "d1");
        Directory.Delete(bob.Folder, true);

        var result = alice.Send("bob.local");

        Assert.Empty(result.Sent);
        Assert.Equal("d1", Assert.Single(result.Failed).Id);
        Assert.Contains("not reachable", result.Failed[0].Reason);
        Assert.True(Directory.Exists(Path.Combine(alice.Folder, "outbox", "bob.local", "d1")));
        Assert.Contains("failed", LogEvents());
    }

    [Fact]
    public void A_delivery_already_in_the_inbox_counts_as_delivered_after_an_interrupted_send()
    {
        var alice = Join("alice.local");
        var bob = Join("bob.local");
        Put(alice, "bob.local", "d1");
        string there = Path.Combine(bob.Folder, "inbox", "alice.local", "d1");
        Directory.CreateDirectory(there);
        File.WriteAllText(Path.Combine(there, "a.txt"), "hello");

        var result = alice.Send("bob.local");

        Assert.Equal(["d1"], result.Sent);
        Assert.Single(bob.Inbox());
        Assert.True(Directory.Exists(Path.Combine(alice.Folder, "sent", "bob.local", "d1")));
    }

    [Fact]
    public void Dot_names_are_not_sent_and_not_listed()
    {
        var alice = Join("alice.local");
        var bob = Join("bob.local");
        Put(alice, "bob.local", ".half");
        Directory.CreateDirectory(Path.Combine(bob.Folder, "inbox", "alice.local", ".tmp-x"));

        var result = alice.Send("bob.local");

        Assert.Empty(result.Sent);
        Assert.Empty(bob.Inbox());
    }

    [Fact]
    public void Send_with_an_empty_outbox_does_nothing()
    {
        var alice = Join("alice.local");
        Join("bob.local");

        var result = alice.Send("bob.local");

        Assert.Empty(result.Sent);
        Assert.Empty(result.Failed);
    }

    [Fact]
    public void The_same_id_sent_twice_keeps_both_in_sent()
    {
        var alice = Join("alice.local");
        Join("bob.local");
        Put(alice, "bob.local", "d1", text: "one");
        alice.Send("bob.local");
        Put(alice, "bob.local", "d1", text: "two");

        alice.Send("bob.local");

        string sent = Path.Combine(alice.Folder, "sent", "bob.local");
        Assert.Equal("one", File.ReadAllText(Path.Combine(sent, "d1", "a.txt")));
        Assert.Equal("two", File.ReadAllText(Path.Combine(sent, "d1-2", "a.txt")));
    }

    [Fact]
    public void MarkReceived_moves_the_item_from_inbox_to_received()
    {
        var alice = Join("alice.local");
        var bob = Join("bob.local");
        Put(alice, "bob.local", "d1");
        alice.Send("bob.local");

        var item = Assert.Single(bob.Inbox());
        bob.MarkReceived(item);

        Assert.Empty(bob.Inbox());
        Assert.True(File.Exists(Path.Combine(bob.Folder, "received", "alice.local", "d1", "a.txt")));
        Assert.Equal("received", LogEvents()[^1]);
    }

    [Fact]
    public void Client_of_an_unknown_address_throws()
    {
        Assert.Throws<MailException>(() => _server.Client("nobody.local"));
    }

    [Fact]
    public void The_default_registry_follows_FAKEMAIL_HOME()
    {
        string? before = Environment.GetEnvironmentVariable("FAKEMAIL_HOME");
        try
        {
            Environment.SetEnvironmentVariable("FAKEMAIL_HOME", Path.Combine(_root, "elsewhere"));
            Assert.Equal(Path.Combine(_root, "elsewhere"), MailServer.DefaultRegistryFolder());
            Environment.SetEnvironmentVariable("FAKEMAIL_HOME", null);
            Assert.EndsWith("fakemail", MailServer.DefaultRegistryFolder());
        }
        finally { Environment.SetEnvironmentVariable("FAKEMAIL_HOME", before); }
    }
}
