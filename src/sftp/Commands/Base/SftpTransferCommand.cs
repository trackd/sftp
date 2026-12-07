using System.Management.Automation;
using System.Security;

namespace sftp.Commands;
/// <summary>
/// Commands that can also connect for a single run: with -HostName they open their own session,
/// use it for the whole pipeline and close it when they finish, fail or are stopped.
/// </summary>
public abstract class SftpTransferCommand : SftpCommand {
    /// <summary>Whether a temporary connection needs the SFTP subsystem.</summary>
    protected virtual bool ConnectSftp => true;
    /// <summary>
    /// Connect to this server for this command only, instead of using an open session: a name, an IP address or
    /// a Host alias from ~/.ssh/config, optionally as user@host.
    /// </summary>
    [Parameter]
    [Alias("ComputerName")]
    [ArgumentCompleter(typeof(HostNameCompleter))]
    [ValidateNotNullOrEmpty]
    public string? HostName { get; set; }

    /// <summary>The server port, with -HostName.</summary>
    [Parameter]
    [ValidateRange(1, 65535)]
    public int Port { get; set; } = 22;

    /// <summary>User name and password, with -HostName.</summary>
    [Parameter]
    [Credential]
    public PSCredential? Credential { get; set; }

    /// <summary>User name for key login, with -HostName.</summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string? UserName { get; set; }

    /// <summary>Private key files, with -HostName.</summary>
    [Parameter]
    [ArgumentCompleter(typeof(KeyFileCompleter))]
    [ValidateNotNullOrEmpty]
    public string[] KeyFile { get; set; } = [];

    /// <summary>Private keys as text, with -HostName.</summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public SecureString[] PrivateKey { get; set; } = [];

    /// <summary>The passphrase for encrypted private keys, with -HostName.</summary>
    [Parameter]
    public SecureString? KeyPassphrase { get; set; }

    /// <summary>Accepted host key fingerprints, with -HostName.</summary>
    [Parameter]
    [Alias("Fingerprint")]
    [ValidateNotNullOrEmpty]
    public string[] HostKeyFingerprint { get; set; } = [];

    /// <summary>An OpenSSH known_hosts file, with -HostName.</summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string? KnownHostsFile { get; set; }

    /// <summary>Accept any host key, with -HostName. Only for testing.</summary>
    [Parameter]
    public SwitchParameter SkipHostKeyCheck { get; set; }

    /// <summary>The OpenSSH client configuration file, with -HostName.</summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string? ConfigFile { get; set; }

    /// <summary>Do not read the OpenSSH client configuration, with -HostName.</summary>
    [Parameter]
    public SwitchParameter IgnoreSshConfig { get; set; }

    /// <summary>Seconds to wait for connection and authentication, with -HostName.</summary>
    [Parameter]
    [ValidateRange(1, 3600)]
    public int ConnectTimeout { get; set; } = 30;

    /// <summary>Seconds between keep-alive messages; zero disables them, with -HostName.</summary>
    [Parameter]
    [ValidateRange(0, 3600)]
    public int KeepAliveInterval { get; set; }

    private static readonly string[] ConnectionParameters =
        [nameof(Port), nameof(Credential), nameof(UserName), nameof(KeyFile), nameof(PrivateKey), nameof(KeyPassphrase), nameof(HostKeyFingerprint), nameof(KnownHostsFile), nameof(SkipHostKeyCheck),
            nameof(ConfigFile), nameof(IgnoreSshConfig), nameof(ConnectTimeout), nameof(KeepAliveInterval)];

    /// <inheritdoc/>
    protected override void BeginProcessing() {
        base.BeginProcessing();
        if (HostName is null) {
            string? stray = ConnectionParameters.FirstOrDefault(MyInvocation.BoundParameters.ContainsKey);
            if (stray is not null) {
                ThrowTerminatingError(new ErrorRecord(
                    new PSArgumentException($"-{stray} is only used with -HostName, to connect for this command."),
                    "HostNameRequired",
                    ErrorCategory.InvalidArgument,
                    stray));
            }

            return;
        }

        if (Session is not null) {
            ThrowTerminatingError(new ErrorRecord(
                new PSArgumentException("Use either -Session or -HostName, not both."),
                "SessionAndHostName",
                ErrorCategory.InvalidArgument,
                HostName));
        }

        if (Credential is not null && UserName is not null) {
            ThrowTerminatingError(new ErrorRecord(
                new PSArgumentException("Use either -Credential or -UserName, not both."),
                "CredentialAndUserName",
                ErrorCategory.InvalidArgument,
                UserName));
        }

        var options = new ConnectOptions {
            HostName = HostName,
            Port = MyInvocation.BoundParameters.ContainsKey(nameof(Port)) ? Port : null,
            Credential = Credential,
            UserName = UserName,
            KeyFile = KeyFile,
            PrivateKey = PrivateKey,
            KeyPassphrase = KeyPassphrase,
            HostKeyFingerprint = HostKeyFingerprint,
            KnownHostsFile = KnownHostsFile,
            SkipHostKeyCheck = SkipHostKeyCheck,
            ConfigFile = ConfigFile,
            IgnoreSshConfig = IgnoreSshConfig.IsPresent,
            ConnectTimeout = MyInvocation.BoundParameters.ContainsKey(nameof(ConnectTimeout)) ? ConnectTimeout : null,
            KeepAliveInterval = MyInvocation.BoundParameters.ContainsKey(nameof(KeepAliveInterval)) ? KeepAliveInterval : null,
        };
        SftpSession session;
        try {
            session = new SessionConnector(SessionState, WriteVerbose, WriteWarning).Connect(options, PipelineStopToken, ConnectSftp);
        }
        catch (SessionConnectException error) {
            FlushVerbose();
            ThrowTerminatingError(error.ErrorRecord);

            return;
        }

        UseOwnedSession(session);
        // Registered so piped results can find it by name, but never as the current session.
        SessionRegistry.Current.Add(session, null, isPrivate: true);
        FlushVerbose();
    }
}
