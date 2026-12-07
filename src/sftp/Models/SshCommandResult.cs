namespace sftp;
/// <summary>The outcome of a command run with Invoke-SshCommand.</summary>
/// <param name="Command">The command that ran.</param>
/// <param name="Output">What the command wrote to standard output.</param>
/// <param name="Error">What the command wrote to standard error.</param>
/// <param name="ExitStatus">The exit code, evaluated against SuccessExitCode. Null when the command was killed by a signal.</param>
/// <param name="Duration">How long the command took.</param>
public sealed record SshCommandResult(string Command, string Output, string Error, int? ExitStatus, TimeSpan Duration) {
    private static readonly IReadOnlyList<int> s_defaultSuccessExitCode = Array.AsReadOnly<int>([0]);

    /// <summary>The accepted exit codes. Defaults to zero.</summary>
    public IReadOnlyList<int> SuccessExitCode { get; init; } = s_defaultSuccessExitCode;

    /// <summary>True when the command exited with an accepted code. A signal is never success.</summary>
    public bool Success => ExitStatus is { } code && SuccessExitCode.Contains(code);

    /// <summary>True when output was emitted as chunks instead of captured in Output and Error.</summary>
    public bool OutputStreamed { get; init; }

    /// <summary>The name of the session the command ran on.</summary>
    public string SessionName { get; init; } = "";
}
