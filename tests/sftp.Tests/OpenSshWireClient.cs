using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;
using sftp.TestServer;

namespace sftp.Tests;

/// <summary>Uses the independent OpenSSH client to carry raw SFTP requests to either server.</summary>
internal sealed class OpenSshWireClient : IDisposable {
    private readonly Process _process;
    private readonly Task<string> _errors;
    private readonly Dictionary<string, string> _handles = new(StringComparer.Ordinal);
    private uint _requestId;
    public string Root { get; }
    public List<string> Transcript { get; } = [];

    public OpenSshWireClient(int port, string user, string keyFile, string knownHosts, string root) {
        Root = root;
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("SFTP_CONFORMANCE_SSH") ?? "ssh") {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in new[] { "-T", "-F", "none", "-o", "IdentitiesOnly=yes", "-o", "BatchMode=yes", "-o", "ConnectTimeout=5", "-o", "StrictHostKeyChecking=accept-new",
            "-o", "UserKnownHostsFile=" + knownHosts, "-i", keyFile, "-p", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "-s", user + "@127.0.0.1", "sftp" }) {
            start.ArgumentList.Add(argument);
        }
        _process = Process.Start(start)!;
        _errors = _process.StandardError.ReadToEndAsync();
        Send(new SshWriter().Byte(1).UInt32(3));
        var version = Read();
        Assert.AreEqual((byte)2, version.ReadByte(), "SFTP version response");
        Assert.AreEqual(3u, version.ReadUInt32(), "SFTP version");
    }

    public string Path(string path) => path.Length == 0 ? Root : Root + "/" + path;

    public void Request(string label, byte type, Action<SshWriter> arguments, string? saveHandle = null, bool times = false) {
        uint id = ++_requestId;
        var packet = new SshWriter().Byte(type).UInt32(id);
        arguments(packet);
        Send(packet);
        var reader = Read();
        byte reply = reader.ReadByte();
        Assert.AreEqual(id, reader.ReadUInt32(), label + ": response request id");
        object outcome = reply switch {
            101 => new { status = reader.ReadUInt32() }, // Messages are OS-specific; compare protocol status codes.
            102 => SaveHandle(reader.ReadString(), saveHandle ?? label),
            103 => ReadData(reader),
            104 => ReadNames(reader, times),
            105 => ReadAttributes(reader, times),
            201 => new { extended = ReadNumbers(reader) },
            _ => throw new AssertFailedException("Unexpected SFTP reply " + reply),
        };
        Transcript.Add(label + ":" + JsonSerializer.Serialize(outcome));
    }

    public void Open(string label, string path, uint flags, uint? permissions = null) =>
        Request(label, 3, w => { w.String(Path(path)).UInt32(flags).UInt32(permissions.HasValue ? 4u : 0u); if (permissions.HasValue) { w.UInt32(permissions.Value); } }, label);
    public void Close(string handle) => Request("close-" + handle, 4, w => w.String(Handle(handle)));
    public void Write(string label, string handle, ulong offset, string data) => Request(label, 6, w => w.String(Handle(handle)).UInt64(offset).String(data));
    public void ReadFile(string label, string handle, ulong offset, uint length) => Request(label, 5, w => w.String(Handle(handle)).UInt64(offset).UInt32(length));
    public void Stat(string label, string path, byte type = 17, bool times = false) => Request(label, type, w => w.String(Path(path)), times: times);
    public void Chmod(string path, uint mode) => Request("chmod-" + path, 9, w => w.String(Path(path)).UInt32(4).UInt32(mode));
    public void Mkdir(string path, uint mode = 0x1ED) => Request("mkdir-" + path, 14, w => w.String(Path(path)).UInt32(4).UInt32(mode));
    public void Remove(string path, bool directory = false) => Request("remove-" + path, directory ? (byte)15 : (byte)13, w => w.String(Path(path)));
    public void Rename(string from, string to, bool posix = false) => Request("rename-" + from + "-" + to, posix ? (byte)200 : (byte)18,
        w => { if (posix) { w.String("posix-rename@openssh.com"); } w.String(Path(from)).String(Path(to)); });
    public string Handle(string label) => _handles.GetValueOrDefault(label, "invalid-handle");

    public void Seed(string path, string content = "original") {
        Open("seed", path, 26);
        for (int offset = 0; offset < content.Length; offset += 64 * 1024) {
            Write("seed-write", "seed", (ulong)offset, content.Substring(offset, Math.Min(64 * 1024, content.Length - offset)));
        }
        Close("seed");
    }

    private static object ReadData(SshReader reader) {
        byte[] bytes = reader.ReadBinary();
        return bytes.Length < 1024 ? (object)new { data = Convert.ToHexString(bytes) } : new { length = bytes.Length, sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) };
    }

    private object SaveHandle(string handle, string label) {
        _handles[label] = handle;
        return new { handle = "opened" }; // Handles are intentionally opaque and differ between implementations.
    }

    private object[] ReadNames(SshReader reader, bool times) {
        var entries = new List<object>();
        uint count = reader.ReadUInt32();
        for (uint i = 0; i < count; i++) {
            string name = reader.ReadString().Replace(Root, "<root>", StringComparison.Ordinal);
            reader.ReadString(); // Human-readable longname includes account names and localized dates.
            entries.Add(new { name, attributes = ReadAttributes(reader, times) });
        }
        return entries.OrderBy(entry => JsonSerializer.Serialize(entry), StringComparer.Ordinal).ToArray();
    }

    private static object ReadAttributes(SshReader reader, bool times) {
        uint flags = reader.ReadUInt32();
        ulong? size = (flags & 1) != 0 ? reader.ReadUInt64() : null;
        uint? uid = (flags & 2) != 0 ? reader.ReadUInt32() : null;
        uint? gid = (flags & 2) != 0 ? reader.ReadUInt32() : null;
        uint? mode = (flags & 4) != 0 ? reader.ReadUInt32() : null;
        uint? atime = (flags & 8) != 0 ? reader.ReadUInt32() : null;
        uint? mtime = (flags & 8) != 0 ? reader.ReadUInt32() : null;
        return new { flags, size = (mode & 0xF000) == 0x4000 ? null : size, uid, gid, mode, atime = times ? atime : null, mtime = times ? mtime : null };
    }

    private static ulong[] ReadNumbers(SshReader reader) {
        var values = new List<ulong>();
        while (reader.HasMore) { values.Add(reader.ReadUInt64()); }
        return [.. values];
    }

    private void Send(SshWriter packet) {
        byte[] bytes = packet.ToArray();
        _process.StandardInput.BaseStream.Write(new SshWriter().UInt32((uint)bytes.Length).Raw(bytes).ToArray());
        _process.StandardInput.BaseStream.Flush();
    }

    private SshReader Read() {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try {
            var stream = _process.StandardOutput.BaseStream;
            byte[] length = new byte[4];
            stream.ReadExactlyAsync(length, timeout.Token).AsTask().GetAwaiter().GetResult();
            uint size = BinaryPrimitives.ReadUInt32BigEndian(length);
            Assert.IsInRange(1u, 1024u * 1024, size);
            byte[] packet = new byte[size];
            stream.ReadExactlyAsync(packet, timeout.Token).AsTask().GetAwaiter().GetResult();
            return new SshReader(packet);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException) {
            if (!_process.HasExited) { _process.Kill(entireProcessTree: true); }
            throw new AssertFailedException("SFTP transport failed: " + _errors.GetAwaiter().GetResult(), error);
        }
    }

    public void Dispose() {
        _process.StandardInput.Close();
        if (!_process.WaitForExit(2000)) { _process.Kill(entireProcessTree: true); }
        _process.Dispose();
    }
}
