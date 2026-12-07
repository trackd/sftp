using System.Management.Automation;
using System.Security;
using System.Security.Cryptography;
using sftp.TestServer;

namespace sftp.Commands;

/// <summary>Starts a loopback-only server for testing scripts that use SFTP.</summary>
[Cmdlet(VerbsLifecycle.Start, "SftpTestServer", SupportsShouldProcess = true)]
[OutputType(typeof(SftpTestServer))]
public sealed class StartSftpTestServerCommand : PSCmdlet {
    [Parameter(Position = 0)]
    [ValidateNotNullOrEmpty]
    public string? Root { get; set; }

    [Parameter]
    [ValidateRange(0, 65535)]
    public int Port { get; set; }

    [Parameter]
    [ValidateNotNull]
    public PSCredential? Credential { get; set; }

    [Parameter]
    [ValidateNotNullOrEmpty]
    public string[] AuthorizedKeyFile { get; set; } = [];

    [Parameter]
    public SwitchParameter NoPosixRename { get; set; }

    [Parameter]
    public SwitchParameter NoStatVfs { get; set; }

    protected override void ProcessRecord() {
        try {
            string root = Root is null ? Path.Join(Path.GetTempPath(), "sftp-test-" + Guid.NewGuid().ToString("N")) :
                SessionState.Path.GetUnresolvedProviderPathFromPSPath(Root);
            if (!ShouldProcess(root, "Start loopback SFTP test server")) { return; }
            PSCredential credential = Credential ?? CreateCredential();
            string[] keys = [.. AuthorizedKeyFile.SelectMany(path => File.ReadAllLines(SessionState.Path.GetUnresolvedProviderPathFromPSPath(path)))];
            LocalSftpServer server = LocalSftpServer.Start(root, credential.UserName, credential.GetNetworkCredential().Password,
                Port, keys, !NoPosixRename.IsPresent, !NoStatVfs.IsPresent);
            var result = new SftpTestServer(server, credential);
            try { WriteObject(result); }
            catch { result.Dispose(); throw; }
        }
        catch (Exception error) when (error is IOException or ArgumentException or FormatException or System.Net.Sockets.SocketException or UnauthorizedAccessException) {
            ThrowTerminatingError(new ErrorRecord(error, "SftpTestServerStartFailed", ErrorCategory.OpenError, Root));
        }
    }

    private static PSCredential CreateCredential() {
        using var password = new SecureString();
        foreach (char character in Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))) {
            password.AppendChar(character);
        }
        password.MakeReadOnly();
        return new PSCredential("tester", password.Copy());
    }
}
