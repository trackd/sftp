using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using sftp.TestServer;

namespace sftp.Tests;

[TestClass]
public sealed class SftpProtocolTests {
    [TestMethod]
    public void OpenAndMkdirApplyCreationPermissions() {
        using var fixture = new ProtocolFixture();
        var open = fixture.Request(new SshWriter().Byte(3).UInt32(1).String("/created").UInt32(10).UInt32(4).UInt32(0x180));
        Assert.AreEqual((byte)102, open.ReadByte());
        Assert.AreEqual(1u, open.ReadUInt32());
        string handle = open.ReadString();
        fixture.ExpectOk(new SshWriter().Byte(4).UInt32(2).String(handle), 2);
        fixture.ExpectOk(new SshWriter().Byte(14).UInt32(3).String("/directory").UInt32(4).UInt32(0x1C0), 3);
        Assert.AreEqual(0x180u, fixture.Options.Permissions[Path.Join(fixture.Root, "created")]);
        Assert.AreEqual(0x1C0u, fixture.Options.Permissions[Path.Join(fixture.Root, "directory")]);
        Assert.IsTrue(File.Exists(Path.Join(fixture.Root, "created")));
        Assert.IsTrue(Directory.Exists(Path.Join(fixture.Root, "directory")));
    }

    [TestMethod]
    public void AnExistingFileKeepsItsPermissionsWhenOpenedWithCreationAttributes() {
        using var fixture = new ProtocolFixture();
        File.WriteAllText(Path.Join(fixture.Root, "existing"), "keep");
        var reply = fixture.Request(new SshWriter().Byte(3).UInt32(1).String("/existing").UInt32(9).UInt32(4).UInt32(0));
        Assert.AreEqual((byte)102, reply.ReadByte());
        Assert.IsFalse(fixture.Options.Permissions.ContainsKey(Path.Join(fixture.Root, "existing")));
        Assert.AreEqual("keep", File.ReadAllText(Path.Join(fixture.Root, "existing")));
    }

    [TestMethod]
    public void WriteOnAReadOnlyHandleReturnsOpenSshBadDescriptorStatusAndLeavesContentIntact() {
        using var fixture = new ProtocolFixture();
        File.WriteAllText(Path.Join(fixture.Root, "file"), "keep");
        var opened = fixture.Request(new SshWriter().Byte(3).UInt32(1).String("/file").UInt32(1).UInt32(0));
        Assert.AreEqual((byte)102, opened.ReadByte());
        opened.ReadUInt32();
        var denied = fixture.Request(new SshWriter().Byte(6).UInt32(2).String(opened.ReadString()).UInt64(0).String("bad"));
        Assert.AreEqual((byte)101, denied.ReadByte());
        Assert.AreEqual(2u, denied.ReadUInt32());
        Assert.AreEqual(2u, denied.ReadUInt32());
        Assert.AreEqual("keep", File.ReadAllText(Path.Join(fixture.Root, "file")));
    }

    [TestMethod]
    public void UnprivilegedOwnershipChangesAreDeniedRatherThanIgnored() {
        using var fixture = new ProtocolFixture();
        File.WriteAllText(Path.Join(fixture.Root, "file"), "keep");
        var reply = fixture.Request(new SshWriter().Byte(9).UInt32(1).String("/file").UInt32(2).UInt32(2000).UInt32(2000));
        Assert.AreEqual((byte)101, reply.ReadByte());
        Assert.AreEqual(1u, reply.ReadUInt32());
        Assert.AreEqual(3u, reply.ReadUInt32());
        Assert.AreEqual("keep", File.ReadAllText(Path.Join(fixture.Root, "file")));
    }

    [TestMethod]
    public void RenamingCaseAliasesUpdatesOpenHandlesAndDetachesOverwrittenHandles() {
        using var fixture = new ProtocolFixture();
        File.WriteAllText(Path.Join(fixture.Root, "Source"), "source");
        File.WriteAllText(Path.Join(fixture.Root, "Target"), "target");
        string sourceHandle = Open("/Source", 1);
        string targetHandle = Open("/Target", 2);
        string source = OperatingSystem.IsWindows() ? "/source" : "/Source";
        string target = OperatingSystem.IsWindows() ? "/target" : "/Target";
        fixture.ExpectOk(new SshWriter().Byte(18).UInt32(3).String(source).String("/renamed"), 3);
        fixture.ExpectOk(new SshWriter().Byte(10).UInt32(4).String(sourceHandle).UInt32(4).UInt32(0x100), 4);
        Assert.AreEqual(0x100u, fixture.Options.Permissions[Path.Join(fixture.Root, "renamed")]);
        Assert.IsFalse(fixture.Options.Permissions.ContainsKey(Path.Join(fixture.Root, "Source")));
        File.WriteAllText(Path.Join(fixture.Root, "replacement"), "replacement");
        fixture.ExpectOk(new SshWriter().Byte(200).UInt32(5).String("posix-rename@openssh.com").String("/replacement").String(target), 5);
        fixture.ExpectOk(new SshWriter().Byte(10).UInt32(6).String(targetHandle).UInt32(4).UInt32(0), 6);
        Assert.AreEqual(0x1A4u, fixture.Options.Permissions.GetValueOrDefault(Path.Join(fixture.Root, target[1..]), 0x1A4u));
        Assert.AreEqual("replacement", File.ReadAllText(Path.Join(fixture.Root, target[1..])));

        string Open(string path, uint id) {
            var reply = fixture.Request(new SshWriter().Byte(3).UInt32(id).String(path).UInt32(3).UInt32(0));
            Assert.AreEqual((byte)102, reply.ReadByte());
            Assert.AreEqual(id, reply.ReadUInt32());
            return reply.ReadString();
        }
    }

    [TestMethod]
    public void FolderCaseAliasRenamesMigrateChildPermissions() {
        using var fixture = new ProtocolFixture();
        Directory.CreateDirectory(Path.Join(fixture.Root, "Folder"));
        File.WriteAllText(Path.Join(fixture.Root, "Folder", "file"), "keep");
        fixture.Options.Permissions[Path.Join(fixture.Root, "Folder")] = 0x1C0;
        fixture.Options.Permissions[Path.Join(fixture.Root, "Folder", "file")] = 0x100;
        string source = OperatingSystem.IsWindows() ? "/folder" : "/Folder";
        fixture.ExpectOk(new SshWriter().Byte(18).UInt32(1).String(source).String("/renamed"), 1);
        Assert.AreEqual(0x1C0u, fixture.Options.Permissions[Path.Join(fixture.Root, "renamed")]);
        Assert.AreEqual(0x100u, fixture.Options.Permissions[Path.Join(fixture.Root, "renamed", "file")]);
        Assert.IsFalse(fixture.Options.Permissions.ContainsKey(Path.Join(fixture.Root, "Folder", "file")));
        var opened = fixture.Request(new SshWriter().Byte(3).UInt32(2).String("/renamed/file").UInt32(1).UInt32(0));
        Assert.AreEqual((byte)102, opened.ReadByte());
        Assert.AreEqual(2u, opened.ReadUInt32());
        string handle = opened.ReadString();
        fixture.ExpectOk(new SshWriter().Byte(10).UInt32(3).String(handle).UInt32(4).UInt32(0x180), 3);
        Assert.AreEqual(0x180u, fixture.Options.Permissions[Path.Join(fixture.Root, "renamed", "file")]);
        Assert.IsFalse(fixture.Options.Permissions.ContainsKey(Path.Join(fixture.Root, "Folder", "file")));
        Assert.AreEqual("keep", File.ReadAllText(Path.Join(fixture.Root, "renamed", "file")));
    }

    [TestMethod]
    public async Task ConcurrentDirectoryRenamesAndUnlinksPreserveOpenHandles() {
        using var fixture = new ProtocolFixture();
        using var renamer = new ProtocolFixture(fixture.Options);
        using var remover = new ProtocolFixture(fixture.Options);
        Directory.CreateDirectory(Path.Join(fixture.Root, "source"));
        var handles = new List<string>();
        for (uint i = 0; i < 100; i++) {
            string name = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            File.WriteAllText(Path.Join(fixture.Root, "source", name), "keep");
            var reply = fixture.Request(new SshWriter().Byte(3).UInt32(i).String("/source/" + name).UInt32(3).UInt32(0));
            Assert.AreEqual((byte)102, reply.ReadByte());
            Assert.AreEqual(i, reply.ReadUInt32());
            handles.Add(reply.ReadString());
        }
        using var start = new ManualResetEventSlim();
        Task rename = Task.Run(() => {
            start.Wait();
            bool moved = false;
            for (uint i = 0; i < 400; i++) {
                var reply = renamer.Request(new SshWriter().Byte(18).UInt32(i).String(moved ? "/moved" : "/source").String(moved ? "/source" : "/moved"));
                Assert.AreEqual((byte)101, reply.ReadByte());
                Assert.AreEqual(i, reply.ReadUInt32());
                uint status = reply.ReadUInt32();
                // Windows may deny moving a directory containing delete-pending
                // open children. A protocol failure is valid; a lost channel is not.
                Assert.IsTrue(status == 0 || OperatingSystem.IsWindows() && status == 4);
                if (status == 0) { moved = !moved; }
            }
        });
        Task unlink = Task.Run(() => {
            start.Wait();
            for (uint i = 0; i < 100; i++) {
                string name = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                foreach (string parent in new[] { "/source/", "/moved/" }) {
                    var reply = remover.Request(new SshWriter().Byte(13).UInt32(i).String(parent + name));
                    Assert.AreEqual((byte)101, reply.ReadByte());
                    Assert.AreEqual(i, reply.ReadUInt32());
                    uint status = reply.ReadUInt32();
                    Assert.IsTrue(status is 0 or 2, "Unlink must succeed or report a concurrently missing path.");
                }
            }
        });
        start.Set();
        await Task.WhenAll(rename, unlink).WaitAsync(TimeSpan.FromSeconds(15));
        foreach (string handle in handles) {
            fixture.ExpectOk(new SshWriter().Byte(10).UInt32(1000).String(handle).UInt32(4).UInt32(0x100), 1000);
            var reply = fixture.Request(new SshWriter().Byte(5).UInt32(1001).String(handle).UInt64(0).UInt32(4));
            Assert.AreEqual((byte)103, reply.ReadByte());
            Assert.AreEqual(1001u, reply.ReadUInt32());
            CollectionAssert.AreEqual("keep"u8.ToArray(), reply.ReadBinary());
            var attributes = fixture.Request(new SshWriter().Byte(8).UInt32(1002).String(handle));
            Assert.AreEqual((byte)105, attributes.ReadByte());
            Assert.AreEqual(1002u, attributes.ReadUInt32());
            Assert.AreEqual(15u, attributes.ReadUInt32());
            Assert.AreEqual(4ul, attributes.ReadUInt64());
            Assert.AreEqual(1000u, attributes.ReadUInt32());
            Assert.AreEqual(1000u, attributes.ReadUInt32());
            Assert.AreEqual(0x8100u, attributes.ReadUInt32());
        }
    }

    // Feed the SFTP byte stream independently of SSH.NET's request construction.
    // The response still passes through the real channel and SSH packet writer.
    private sealed class ProtocolFixture : IDisposable {
        private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly TcpClient _receiver = new();
        private readonly SshConnection _connection;
        private readonly Channel _channel;
        private readonly Task _worker;
        private readonly bool _ownsRoot;
        public string Root { get; }
        public ServerOptions Options { get; }

        public ProtocolFixture(ServerOptions? shared = null) {
            _ownsRoot = shared is null;
            Root = shared?.Root ?? Path.Join(Path.GetTempPath(), "sftp-protocol-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            Options = shared ?? new ServerOptions { Root = Root, User = "tester", AuthorizedKeys = [], HostKey = _key, HostKeyBlob = [] };
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try {
                _receiver.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
                _receiver.ReceiveTimeout = 5000;
                _connection = new SshConnection(listener.AcceptSocket(), Options);
            }
            finally { listener.Stop(); }
            _channel = new Channel(_connection, 0, 0, 1024 * 1024, 32768, 1024 * 1024);
            _worker = Task.Run(() => new SftpSubsystem(_channel, Options).Run());
            var version = Request(new SshWriter().Byte(1).UInt32(3));
            Assert.AreEqual((byte)2, version.ReadByte());
            Assert.AreEqual(3u, version.ReadUInt32());
        }

        public SshReader Request(SshWriter request) {
            byte[] data = request.ToArray();
            _channel.Input.Write(new SshWriter().UInt32((uint)data.Length).Raw(data).ToArray());
            var stream = _receiver.GetStream();
            byte[] length = new byte[4];
            stream.ReadExactly(length);
            byte[] body = new byte[BinaryPrimitives.ReadUInt32BigEndian(length)];
            stream.ReadExactly(body);
            Assert.AreEqual((byte)94, body[1]);
            var payload = new SshReader(body, 6);
            var framed = new SshReader(payload.ReadBinary());
            return new SshReader(framed.ReadBytes((int)framed.ReadUInt32()));
        }

        public void ExpectOk(SshWriter request, uint id) {
            var reply = Request(request);
            Assert.AreEqual((byte)101, reply.ReadByte());
            Assert.AreEqual(id, reply.ReadUInt32());
            uint status = reply.ReadUInt32();
            Assert.AreEqual(0u, status, reply.ReadString());
        }

        public void Dispose() {
            _channel.Input.Complete();
            try {
                Assert.IsTrue(_worker.Wait(TimeSpan.FromSeconds(5)), "SFTP worker did not stop.");
            }
            finally {
                _connection.Dispose();
                _receiver.Dispose();
                _key.Dispose();
                if (_ownsRoot) { Directory.Delete(Root, recursive: true); }
            }
        }
    }
}
