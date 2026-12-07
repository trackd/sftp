using System.Collections.Concurrent;
using System.Formats.Asn1;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace sftp.TestServer;

internal sealed class ServerOptions {
    public Lock NamespaceLock { get; } = new();
    public required string Root { get; init; }
    public required string User { get; init; }
    public string? Password { get; init; }
    public required IReadOnlyList<byte[]> AuthorizedKeys { get; init; }
    public bool PosixRename { get; init; } = true;
    public bool StatVfs { get; init; } = true;
    public bool SftpEnabled { get; init; } = true;
    public ConcurrentDictionary<string, uint> Permissions { get; } = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    public required ECDsa HostKey { get; init; }
    public required byte[] HostKeyBlob { get; init; }
    public ConcurrentDictionary<FileStream, OpenFileState> OpenFiles { get; } = new();
    public ConcurrentDictionary<(string Parent, string Name), string> EncodedNames { get; } = new();
    public ConcurrentDictionary<string, string> OriginalNames { get; } = new(StringComparer.Ordinal);
}

internal sealed class OpenFileState(string path, uint mode) {
    public string? Path { get; set; } = path;
    public uint Mode { get; set; } = mode;
}

/// <summary>A loopback-only SSH/SFTP v3 fixture. Dispose to stop listening and disconnect clients.</summary>
public sealed class LocalSftpServer : IDisposable {
    private readonly TcpListener _listener;
    private readonly ECDsa _hostKey;
    private readonly Thread _acceptThread;
    private readonly ConcurrentDictionary<SshConnection, Thread> _connections = new();
    private int _stopped;

    private LocalSftpServer(ServerOptions options, int port) {
        Root = options.Root;
        UserName = options.User;
        _hostKey = options.HostKey;
        HostKeyFingerprint = "ecdsa-sha2-nistp256 256 " + Convert.ToBase64String(SHA256.HashData(options.HostKeyBlob)).TrimEnd('=');
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptThread = new Thread(() => Accept(options)) { IsBackground = true, Name = "sftp test listener" };
        _acceptThread.Start();
    }

    public string HostName { get; } = "127.0.0.1";
    public int Port { get; }
    public string Root { get; }
    public string UserName { get; }
    public string HostKeyFingerprint { get; }
    public bool IsRunning => Volatile.Read(ref _stopped) == 0;

    /// <summary>Starts a fixture without external programs or services. Root contents are never deleted.</summary>
    public static LocalSftpServer Start(string root, string userName, string? password, int port = 0,
        IEnumerable<string>? authorizedKeys = null, bool posixRename = true, bool statVfs = true, bool sftpEnabled = true) {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        ArgumentOutOfRangeException.ThrowIfNegative(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        string fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        Directory.CreateDirectory(fullRoot);
        if ((File.GetAttributes(fullRoot) & FileAttributes.ReparsePoint) != 0) {
            throw new ArgumentException("The root must not be a symbolic link or reparse point.", nameof(root));
        }
        var keys = new List<byte[]>();
        foreach (string line in authorizedKeys ?? []) {
            string[] fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2 || fields[0] != "ecdsa-sha2-nistp256") {
                throw new ArgumentException("Only ECDSA nistp256 public keys are supported.", nameof(authorizedKeys));
            }
            keys.Add(Convert.FromBase64String(fields[1]));
        }
        if (password is null && keys.Count == 0) {
            throw new ArgumentException("Supply a password or an authorized public key.", nameof(password));
        }
        var hostKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try {
            ECParameters parameters = hostKey.ExportParameters(false);
            byte[] blob = new SshWriter().String("ecdsa-sha2-nistp256").String("nistp256")
                .Binary([0x04, .. parameters.Q.X!, .. parameters.Q.Y!]).ToArray();
            return new LocalSftpServer(new ServerOptions {
                Root = fullRoot,
                User = userName,
                Password = password,
                AuthorizedKeys = keys,
                PosixRename = posixRename,
                StatVfs = statVfs,
                SftpEnabled = sftpEnabled,
                HostKey = hostKey,
                HostKeyBlob = blob,
            }, port);
        }
        catch {
            hostKey.Dispose();
            throw;
        }
    }

    private void Accept(ServerOptions options) {
        try {
            while (IsRunning) {
                Socket socket = _listener.AcceptSocket();
                socket.NoDelay = true;
                var connection = new SshConnection(socket, options);
                var thread = new Thread(() => {
                    try { connection.Run(); }
                    finally { _connections.TryRemove(connection, out _); }
                }) { IsBackground = true, Name = "sftp test connection" };
                _connections[connection] = thread;
                thread.Start();
            }
        }
        catch (SocketException) when (!IsRunning) { }
        catch (ObjectDisposedException) when (!IsRunning) { }
    }

    public void Dispose() {
        if (Interlocked.Exchange(ref _stopped, 1) != 0) {
            return;
        }
        _listener.Stop();
        _acceptThread.Join();
        var connections = _connections.ToArray();
        foreach (var pair in connections) { pair.Key.Dispose(); }
        foreach (var pair in connections) { pair.Value.Join(TimeSpan.FromSeconds(5)); }
        _hostKey.Dispose();
    }

    /// <summary>Generates an ECDSA PEM private key and its OpenSSH public key using .NET.</summary>
    public static (string PrivateKey, string PublicKey) CreateClientKey(string? passphrase = null) {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ECParameters parameters = key.ExportParameters(false);
        byte[] blob = new SshWriter().String("ecdsa-sha2-nistp256").String("nistp256")
            .Binary([0x04, .. parameters.Q.X!, .. parameters.Q.Y!]).ToArray();
        string pem = passphrase is null ? key.ExportECPrivateKeyPem() : ExportEncryptedKey(parameters, key.ExportParameters(true).D!, passphrase);
        return (pem, "ecdsa-sha2-nistp256 " + Convert.ToBase64String(blob) + " sftp-test");
    }

    // Omit the redundant curve field inside ECPrivateKey: SSH.NET's PKCS#8 reader expects
    // the curve in PrivateKeyInfo.AlgorithmIdentifier and the public point in ECPrivateKey.
    private static string ExportEncryptedKey(ECParameters parameters, byte[] scalar, string passphrase) {
        var ec = new AsnWriter(AsnEncodingRules.DER);
        ec.PushSequence();
        ec.WriteInteger(1);
        ec.WriteOctetString(scalar);
        var publicTag = new Asn1Tag(TagClass.ContextSpecific, 1, true);
        ec.PushSequence(publicTag);
        ec.WriteBitString([0x04, .. parameters.Q.X!, .. parameters.Q.Y!]);
        ec.PopSequence(publicTag);
        ec.PopSequence();
        var info = new AsnWriter(AsnEncodingRules.DER);
        info.PushSequence();
        info.WriteInteger(0);
        info.PushSequence();
        info.WriteObjectIdentifier("1.2.840.10045.2.1");
        info.WriteObjectIdentifier("1.2.840.10045.3.1.7");
        info.PopSequence();
        info.WriteOctetString(ec.Encode());
        info.PopSequence();
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        using var aes = Aes.Create();
        aes.Key = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, 100000, HashAlgorithmName.SHA256, 32);
        aes.GenerateIV();
        byte[] encrypted = aes.EncryptCbc(info.Encode(), aes.IV);
        var output = new AsnWriter(AsnEncodingRules.DER);
        output.PushSequence();
        output.PushSequence();
        output.WriteObjectIdentifier("1.2.840.113549.1.5.13"); // PBES2
        output.PushSequence();
        output.PushSequence();
        output.WriteObjectIdentifier("1.2.840.113549.1.5.12"); // PBKDF2
        output.PushSequence();
        output.WriteOctetString(salt);
        output.WriteInteger(100000);
        output.PushSequence();
        output.WriteObjectIdentifier("1.2.840.113549.2.9"); // HMAC-SHA256
        output.WriteNull();
        output.PopSequence();
        output.PopSequence();
        output.PopSequence();
        output.PushSequence();
        output.WriteObjectIdentifier("2.16.840.1.101.3.4.1.42"); // AES-256-CBC
        output.WriteOctetString(aes.IV);
        output.PopSequence();
        output.PopSequence();
        output.PopSequence();
        output.WriteOctetString(encrypted);
        output.PopSequence();
        CryptographicOperations.ZeroMemory(scalar);
        return PemEncoding.WriteString("ENCRYPTED PRIVATE KEY", output.Encode());
    }
}
