using System.Net;
using System.Net.Sockets;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Common;
using sftp.TestServer;

namespace sftp.Tests;

[TestClass]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "MSTest TestCleanup disposes the fixture after each test.")]
public sealed class TestServerTests {
    private string _root = null!;
    private LocalSftpServer _server = null!;
    private SftpClient _client = null!;

    [TestInitialize]
    public void Start() {
        _root = Path.Join(Path.GetTempPath(), "sftp-wire-" + Guid.NewGuid().ToString("N"));
        _server = LocalSftpServer.Start(_root, "tester", "test-password");
        _client = new SftpClient(_server.HostName, _server.Port, "tester", "test-password") {
            OperationTimeout = TimeSpan.FromSeconds(5),
        };
        _client.Connect();
    }

    [TestCleanup]
    public void Stop() {
        _client?.Dispose();
        _server?.Dispose();
        if (Directory.Exists(_root)) { Directory.Delete(_root, recursive: true); }
    }

    [TestMethod]
    public void DeniedReadAndWriteReturnPermissionDenied() {
        _client.WriteAllText("/file", "original");
        _client.ChangePermissions("/file", 0);
        Assert.ThrowsExactly<SftpPermissionDeniedException>(() => _client.ReadAllText("/file"));
        Assert.ThrowsExactly<SftpPermissionDeniedException>(() => _client.WriteAllText("/file", "changed"));
        Assert.AreEqual("original", File.ReadAllText(Path.Join(_root, "file")));
        _client.ChangePermissions("/file", 600); // SSH.NET accepts octal digits as a decimal number.
        Assert.AreEqual("original", _client.ReadAllText("/file"));
    }

    [TestMethod]
    public void DirectoryPermissionsControlCreationRemovalAndTraversal() {
        _client.CreateDirectory("/folder");
        _client.WriteAllText("/folder/file", "keep");
        _client.ChangePermissions("/folder", 500);
        Assert.ThrowsExactly<SftpPermissionDeniedException>(() => _client.WriteAllText("/folder/new", "blocked"));
        Assert.ThrowsExactly<SftpPermissionDeniedException>(() => _client.DeleteFile("/folder/file"));
        _client.ChangePermissions("/folder", 400); // No search permission.
        Assert.ThrowsExactly<SftpPermissionDeniedException>(() => _client.GetAttributes("/folder/file"));
        _client.ChangePermissions("/folder", 700);
        Assert.AreEqual("keep", _client.ReadAllText("/folder/file"));
    }

    [TestMethod]
    public void AppendWritesIgnoreTheRequestedOffset() {
        _client.WriteAllText("/file", "start");
        using (var stream = _client.Open("/file", FileMode.Append, FileAccess.Write)) {
            stream.Seek(0, SeekOrigin.Begin);
            stream.Write(Encoding.UTF8.GetBytes("-end"));
        }
        Assert.AreEqual("start-end", _client.ReadAllText("/file"));
    }

    [TestMethod]
    public void RenamingPreservesPermissionsAndDeletingClearsThem() {
        _client.WriteAllText("/file", "data");
        _client.ChangePermissions("/file", 400);
        _client.RenameFile("/file", "/renamed");
        Assert.IsFalse(_client.GetAttributes("/renamed").OwnerCanWrite);
        _client.DeleteFile("/renamed");
        _client.WriteAllText("/renamed", "new");
        Assert.IsTrue(_client.GetAttributes("/renamed").OwnerCanWrite);
    }

    [TestMethod]
    public void PosixRenameReplacesTheTargetsPermissionsWithTheSources() {
        _client.WriteAllText("/source", "source");
        _client.WriteAllText("/target", "target");
        _client.ChangePermissions("/target", 0);
        _client.RenameFile("/source", "/target", isPosix: true);
        Assert.AreEqual("source", _client.ReadAllText("/target"));
        Assert.IsTrue(_client.GetAttributes("/target").OwnerCanWrite);
    }

    [TestMethod]
    public void DescendantRenameLeavesTheExistingDestinationIntact() {
        _client.CreateDirectory("/source");
        _client.CreateDirectory("/source/child");
        _client.WriteAllText("/source/keep", "preserved");
        Assert.Throws<SshException>(() => _client.RenameFile("/source", "/source/child", isPosix: true));
        Assert.IsTrue(_client.Exists("/source/child"));
        Assert.AreEqual("preserved", _client.ReadAllText("/source/keep"));
    }

    [TestMethod]
    public void RenamingCaseAliasesPreservesSourceAndReplacesTargetPermissions() {
        _client.WriteAllText("/Source", "source");
        _client.WriteAllText("/Target", "target");
        _client.ChangePermissions("/Source", 400);
        _client.ChangePermissions("/Target", 0);
        string source = OperatingSystem.IsWindows() ? "/source" : "/Source";
        string target = OperatingSystem.IsWindows() ? "/target" : "/Target";
        _client.RenameFile(source, target, isPosix: true);
        var attributes = _client.GetAttributes(target);
        Assert.IsTrue(attributes.OwnerCanRead);
        Assert.IsFalse(attributes.OwnerCanWrite);
        Assert.AreEqual("source", _client.ReadAllText(target));
        Assert.ThrowsExactly<SftpPermissionDeniedException>(() => _client.WriteAllText(target, "blocked"));
    }

    [TestMethod]
    public void AccessAndModificationTimesRoundTripSeparately() {
        _client.WriteAllText("/file", "data");
        var attributes = _client.GetAttributes("/file");
        attributes.LastAccessTimeUtc = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        attributes.LastWriteTimeUtc = new DateTime(2021, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        _client.SetAttributes("/file", attributes);
        var actual = _client.GetAttributes("/file");
        Assert.AreEqual(attributes.LastAccessTimeUtc, actual.LastAccessTimeUtc);
        Assert.AreEqual(attributes.LastWriteTimeUtc, actual.LastWriteTimeUtc);
    }

    [TestMethod]
    public void GeneratedPlainAndEncryptedKeysAuthenticate() {
        foreach (string? passphrase in new string?[] { null, "secret" }) {
            var pair = LocalSftpServer.CreateClientKey(passphrase);
            using var server = LocalSftpServer.Start(_root, "key-user", null, authorizedKeys: [pair.PublicKey]);
            using var text = new MemoryStream(Encoding.UTF8.GetBytes(pair.PrivateKey));
            using var key = new PrivateKeyFile(text, passphrase);
            using var client = new SftpClient(server.HostName, server.Port, "key-user", key);
            client.Connect();
            client.WriteAllText("/key-file", "authenticated");
            Assert.AreEqual("authenticated", client.ReadAllText("/key-file"));
        }
    }

    [TestMethod]
    public void DisposeWithAnActiveTunnelClosesTheTargetConnection() {
        var target = new TcpListener(IPAddress.Loopback, 0);
        target.Start();
        try {
            using var ssh = new SshClient(_server.HostName, _server.Port, "tester", "test-password");
            ssh.ConnectionInfo.ChannelCloseTimeout = TimeSpan.FromSeconds(1);
            ssh.Connect();
            using var forward = new ForwardedPortLocal("127.0.0.1", 0, "127.0.0.1", (uint)((IPEndPoint)target.LocalEndpoint).Port);
            ssh.AddForwardedPort(forward);
            forward.Start();
            using var local = new TcpClient("127.0.0.1", (int)forward.BoundPort);
            var accept = target.AcceptTcpClientAsync();
            Assert.IsTrue(accept.Wait(TimeSpan.FromSeconds(5)), "Forward did not connect to target.");
            using var far = accept.Result;
            var eof = far.GetStream().ReadAsync(new byte[1]).AsTask();
            _server.Dispose();
            Assert.IsTrue(eof.Wait(TimeSpan.FromSeconds(5)), "Target socket remained open after shutdown.");
            Assert.AreEqual(0, eof.Result);
        }
        finally { target.Stop(); }
    }

    [TestMethod]
    public void DisposeDisconnectsClientsReleasesPortAndPreservesFiles() {
        _client.WriteAllText("/keep", "preserved");
        _server.Dispose();
        _server.Dispose();
        Assert.IsFalse(_server.IsRunning);
        Assert.Throws<SshConnectionException>(() => _client.ReadAllText("/keep"));
        var listener = new TcpListener(IPAddress.Loopback, _server.Port);
        listener.Start();
        listener.Stop();
        Assert.AreEqual("preserved", File.ReadAllText(Path.Join(_root, "keep")));
    }
}
