namespace sftp;

/// <summary>Identifies the remote command output channel.</summary>
public enum SshOutputKind {
    StandardOutput,
    StandardError,
}

/// <summary>A decoded text chunk emitted by Invoke-SshCommand -Stream. Chunks need not be whole lines.</summary>
public sealed record SshCommandOutput(string Command, SshOutputKind Stream, string Text) {
    /// <summary>The session that produced this output.</summary>
    public string SessionName { get; init; } = "";

    public override string ToString() => Text;
}
