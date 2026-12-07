using System.Management.Automation;
using sftp.TestServer;

namespace sftp;

/// <summary>A local test server and the credentials needed to connect to it.</summary>
public sealed class SftpTestServer : IDisposable {
    private readonly LocalSftpServer _server;

    internal SftpTestServer(LocalSftpServer server, PSCredential credential) {
        _server = server;
        Credential = credential;
    }

    public string HostName => _server.HostName;
    public int Port => _server.Port;
    public string Root => _server.Root;
    public string UserName => _server.UserName;
    public PSCredential Credential { get; }
    public string HostKeyFingerprint => _server.HostKeyFingerprint;
    public bool IsRunning => _server.IsRunning;

    /// <summary>Stops listening and disconnects clients; leaves all files in Root intact.</summary>
    public void Dispose() => _server.Dispose();

    public override string ToString() => $"{HostName}:{Port} ({Root})";
}
