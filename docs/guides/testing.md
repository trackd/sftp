# Testing scripts with a local server

[Documentation](../README.md) · [README](../../README.md)

## Start a local fixture

`Start-SftpTestServer` starts a real SSH/SFTP connection endpoint inside PowerShell,
listening only on loopback. It requires no Docker, installed SSH service, `ssh-keygen`
or .NET SDK. Each server gets an ephemeral host key, a random password and an available
port. You can supply `-Root`, `-Port`, `-Credential` and ECDSA nistp256
`-AuthorizedKeyFile` public keys instead.

```powershell
$server = Start-SftpTestServer
try {
    $session = Connect-SftpServer -HostName $server.HostName -Port $server.Port -Credential $server.Credential -HostKeyFingerprint $server.HostKeyFingerprint
    Set-SftpContent -Session $session -Path /example.txt -Value 'test data'
    Get-SftpContent -Session $session -Path /example.txt
}
finally {
    if ($session) { Disconnect-SftpServer -Session $session }
    $server | Stop-SftpTestServer
}
```

Always stop servers in `finally`, or call `$server.Dispose()`. Stopping disconnects
clients and releases the port. It preserves files, including automatically created
temporary roots, so tests can inspect results and control their own cleanup.

The server implements a **test-oriented SFTP v3 subset**, not a production SSH service:

| Area | Behavior |
| --- | --- |
| SSH | ECDH nistp256, ECDSA nistp256 host/client keys, AES-256-GCM; password and keyboard-interactive authentication |
| Files | Read/write, append, directories, stat, rename, delete, size and timestamps |
| Permissions | One virtual owner, uid/gid 1000; SFTP owner read/write/search bits are enforced independently of host ACLs |
| Paths | Rooted virtual paths; symlinks/reparse points rejected; host filesystem case sensitivity applies |
| Extensions | POSIX rename and fixed synthetic statvfs values; disable with `-NoPosixRename` and `-NoStatVfs` |
| SSH exec/SCP | Basic SCP transfers and canned `echo`, `pwd`, `exit`, `fail`, `sleep` commands; no general shell |

Use an isolated fixture directory. This is not a security sandbox; ownership changes,
full POSIX filesystem semantics and broad SSH algorithm compatibility are outside its scope.
Run interoperability tests against OpenSSH as well as this fixture.

## Repository integration tests

The dependency-free implementation lives in [src/sftp.TestServer](../../src/sftp.TestServer). Our standalone
[tests/sftp.TestServer](../../tests/sftp.TestServer) executable hosts the same library for integration tests without
importing the module. Its launcher builds with the .NET SDK and generates client keys
using .NET; consumers of the built module need neither the SDK nor external key tools.
Optional independent-client tests in [tests/OpenSsh.Interop.Tests.ps1](../../tests/OpenSsh.Interop.Tests.ps1) run when
`SFTP_TEST_OPENSSH=1` and the OpenSSH `ssh` and `sftp` programs are available.

## Compare against OpenSSH

From the repository root, with the .NET SDK, OpenSSH client, and a running Podman or Docker engine, run:

```powershell
pwsh -NoProfile -File ./tests/Invoke-OpenSshConformance.ps1 -ContainerEngine Podman
# Or use -ContainerEngine Docker.
```

This provisions an isolated Linux OpenSSH container from a pinned image digest,
compares raw SFTP requests against both implementations, and runs the portable
module integration tests against OpenSSH. The runner always removes its container
and restores the environment. Linux CI runs this check with Docker.
It also starts an SSH-only endpoint with SFTP disabled and runs the one-shot SSH
command tests against that endpoint.

The differential suite exercises all 64 open-flag combinations on existing and
missing files, read/write boundaries, append, handles after rename/delete/replace,
creation modes and umask, file/directory permissions, timestamps, rename variants,
directory enumeration, canonical paths, unusual filenames and error status codes.
It compares file contents and protocol-visible results, rather than expecting only
that both requests succeed. Host-dependent creation times, directory sizes,
human-readable long names, status-message wording and opaque handle IDs are excluded explicitly.
Creation uses a 0022 umask, matching the reference OpenSSH configuration.

On Windows, names that NTFS cannot represent directly use encoded backing names
under the fixture root; SFTP clients still see the original POSIX names.
This comparison covers the implemented SFTP subset. It does not claim support for
all OpenSSH algorithms, symbolic links, general shell execution or its additional
SFTP extensions. Disk capacity remains synthetic and host case sensitivity applies.

See [Start-SftpTestServer](../en-US/Start-SftpTestServer.md) and [Stop-SftpTestServer](../en-US/Stop-SftpTestServer.md) for all fixture options, and [development](development.md) for the module build.
