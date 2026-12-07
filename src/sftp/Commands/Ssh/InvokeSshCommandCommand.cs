using System.Diagnostics;
using System.Management.Automation;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace sftp.Commands;
/// <summary>Runs a command on the server over SSH.</summary>
[Cmdlet(VerbsLifecycle.Invoke, "SshCommand", SupportsShouldProcess = true)]
[OutputType(typeof(SshCommandResult), typeof(SshCommandOutput))]
public sealed class InvokeSshCommandCommand : SftpTransferCommand {
    /// <inheritdoc/>
    protected override bool ConnectSftp => false;
    /// <summary>The command to run, as you would type it in the server's shell. Accepts pipeline input.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [ValidateNotNullOrEmpty]
    public string[] Command { get; set; } = [];

    /// <summary>Seconds to wait for each command before stopping it. 0 waits as long as needed.</summary>
    [Parameter]
    [ValidateRange(0, 86400)]
    public int Timeout { get; set; }

    /// <summary>Emit decoded stdout/stderr chunks while the command runs, followed by its result.</summary>
    [Parameter]
    public SwitchParameter Stream { get; set; }

    /// <summary>The exit codes considered successful. Defaults to zero.</summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public int[] SuccessExitCode { get; set; } = [0];

    private IReadOnlyList<int> _successExitCode = Array.Empty<int>();

    /// <inheritdoc/>
    protected override void BeginProcessing() {
        _successExitCode = Array.AsReadOnly((int[])SuccessExitCode.Clone());
        base.BeginProcessing();
    }

    /// <inheritdoc/>
    protected override void ProcessItems() {
        foreach (string text in Command) {
            if (!ShouldProcess($"{Current.Name}: {text}", "Run command")) {
                continue;
            }

            var timer = Stopwatch.StartNew();
            try {
                SshClient client = Current.GetSshClient(PipelineStopToken);
                using SshCommand command = client.CreateCommand(text);
                if (Timeout > 0) {
                    command.CommandTimeout = TimeSpan.FromSeconds(Timeout);
                }

                if (Stream.IsPresent) {
                    SshCommandStreaming.Execute(command, client.ConnectionInfo.Encoding, Current.Name, chunk => WriteObject(chunk), FlushVerbose, PipelineStopToken);
                }
                else {
                    command.ExecuteAsync(PipelineStopToken).GetAwaiter().GetResult();
                }
                var result = new SshCommandResult(text, Stream.IsPresent ? "" : command.Result, Stream.IsPresent ? "" : command.Error, command.ExitStatus, timer.Elapsed) {
                    SessionName = Current.Name,
                    SuccessExitCode = _successExitCode,
                    OutputStreamed = Stream.IsPresent,
                };
                WriteObject(result);
                if (!result.Success) {
                    string reason = result.ExitStatus is { } code ? $"exit code {code}" : $"signal {command.ExitSignal}";
                    string detail = result.Error.Trim() is { Length: > 0 } stderr ? $": {stderr}" : ".";
                    WriteError(new ErrorRecord(
                        new InvalidOperationException($"'{text}' failed with {reason}{detail}"),
                        "CommandFailed",
                        ErrorCategory.InvalidResult,
                        result));
                }
            }
            catch (OperationCanceledException) when (PipelineStopToken.IsCancellationRequested) {
                throw new PipelineStoppedException();
            }
            catch (Exception error) when (error is SshException or IOException or InvalidOperationException) {
                WriteItemError(error, error is SshOperationTimeoutException ? "CommandTimedOut" : "CommandFailed", text);
            }
        }
    }
}
