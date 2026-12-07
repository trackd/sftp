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

    // Feed the SFTP byte stream independently of SSH.NET's request construction.
    // The response still passes through the real channel and SSH packet writer.
    private sealed class ProtocolFixture : IDisposable {
        private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly TcpClient _receiver = new();
        private readonly SshConnection _connection;
        private readonly Channel _channel;
        private readonly Task _worker;
        public string Root { get; } = Path.Join(Path.GetTempPath(), "sftp-protocol-" + Guid.NewGuid().ToString("N"));
        public ServerOptions Options { get; }

        public ProtocolFixture() {
            Directory.CreateDirectory(Root);
            Options = new ServerOptions { Root = Root, User = "tester", AuthorizedKeys = [], HostKey = _key, HostKeyBlob = [] };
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
            Assert.AreEqual(0u, reply.ReadUInt32());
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
                Directory.Delete(Root, recursive: true);
            }
        }
    }
}
