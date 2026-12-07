using System.Management.Automation;

namespace sftp.Commands;

/// <summary>Stops local test servers.</summary>
[Cmdlet(VerbsLifecycle.Stop, "SftpTestServer", SupportsShouldProcess = true)]
[OutputType(typeof(void))]
public sealed class StopSftpTestServerCommand : PSCmdlet {
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [ValidateNotNullOrEmpty]
    public SftpTestServer[] Server { get; set; } = [];

    protected override void ProcessRecord() {
        foreach (SftpTestServer server in Server) {
            if (ShouldProcess(server.ToString(), "Stop SFTP test server")) {
                server.Dispose();
            }
        }
    }
}
