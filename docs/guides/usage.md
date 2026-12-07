# Using sftp

[Documentation](../README.md) · [README](../../README.md)

## Getting started

### Connect

If you already use `ssh`, this works the same way: `user@host` and the `Host` aliases in
`~/.ssh/config` work, your keys in `~/.ssh` are used, and the server is remembered in
`~/.ssh/known_hosts` the first time you connect. Press Tab after `Connect-SftpServer` to pick a host.

```powershell
Connect-SftpServer deploy@sftp.example.com
Connect-SftpServer backups        # a Host alias from ~/.ssh/config
```

With a password, or a specific key:

```powershell
Connect-SftpServer -HostName sftp.example.com -Credential (Get-Credential)
Connect-SftpServer -HostName sftp.example.com -UserName deploy -KeyFile ./deploy.ppk
```

### For scheduled scripts: pin the fingerprint

Read the server's host key fingerprint once, confirm it with whoever runs the server, and keep it
with your script:

```powershell
Get-SshHostKey -HostName sftp.example.com
Connect-SftpServer -HostName sftp.example.com -UserName deploy -HostKeyFingerprint 'ssh-ed25519 255 X5cCJufoqU3+Or4iPYZA7O2Ztw7v49wVFfGh9+ViYOc'
```

For testing only, `-SkipHostKeyCheck` connects without checking the server at all. The other
commands use the connection automatically; there is no need to pass it around.
### Transfer files

Local paths are on your computer; remote paths (starting with `/`) are on the server.

```powershell
# Upload a file to your home folder on the server
Send-SftpFile ./report.csv

# Upload every CSV file in the local ToSftp folder to /upload on the server
Send-SftpFile -Path ./ToSftp/*.csv -Destination /upload

# See what is on the server
Get-SftpFile -Path /reports

# Download all CSV files in /reports to the local FromSftp folder
Receive-SftpFile -Path /reports/*.csv -Destination ./FromSftp
```

### Disconnect

```powershell
Disconnect-SftpServer
```

## A complete script

Download new reports, then delete them from the server once they have arrived safely:

```powershell
$fingerprint = 'ssh-ed25519 255 X5cCJufoqU3+Or4iPYZA7O2Ztw7v49wVFfGh9+ViYOc'
Connect-SftpServer -HostName sftp.example.com -Credential (Get-Credential) -HostKeyFingerprint $fingerprint
try {
    Get-SftpFile -Path /reports -File |
        Receive-SftpFile -Destination ./FromSftp |
        Where-Object Success |
        Remove-SftpFile
}
finally {
    Disconnect-SftpServer
}
```

## Several servers

Give each connection a name. Files and results remember which server they came from, so piped
commands go back to the right one; use `-Session` to choose a server explicitly.

```powershell
Connect-SftpServer -HostName sftp1.example.com -Credential (Get-Credential) -KnownHostsFile ~/.ssh/known_hosts -Name source
Connect-SftpServer -HostName sftp2.example.com -Credential (Get-Credential) -KnownHostsFile ~/.ssh/known_hosts -Name target

# Copy reports from one server to the other
Get-SftpFile -Session source -Path /reports/*.csv |
    Receive-SftpFile -Destination ./FromSftp |
    Send-SftpFile -Session target -Destination /incoming

Get-SftpSession                          # list open sessions
Get-SftpSession | Disconnect-SftpServer  # close them all
```

## One command, no session

`Send-SftpFile`, `Receive-SftpFile` and `Invoke-SshCommand` can connect for a single command: give `-HostName` (and
`-Credential` or `-KeyFile` if needed) instead of `-Session`. The connection is closed when the command
finishes, fails or is stopped, and your current session is left alone.

```powershell
Send-SftpFile -HostName deploy@web01 -Path ./site.zip -Destination /var/www/
Receive-SftpFile -HostName backup@nas -Path /backup/latest.tar.gz -Destination ./Backups
Invoke-SshCommand -HostName deploy@web01 -Command 'systemctl is-active importer'
'uname -a', 'uptime' | Invoke-SshCommand -HostName deploy@web01
```

One-shot SSH commands connect directly over SSH and work even when SFTP is disabled.
Piped commands reuse one connection. Exit codes outside `-SuccessExitCode` (default `0`)
return a failed result and write an error; use `-ErrorAction Stop` to stop at the first failure.
All three one-shot commands also accept `-PrivateKey`, `-ConfigFile`, `-IgnoreSshConfig`,
`-ConnectTimeout` and `-KeepAliveInterval`.

```powershell
Invoke-SshCommand -HostName web01 -Command 'journalctl -f' -Stream -Timeout 60
Invoke-SshCommand -HostName web01 -Command 'grep needle /var/log/app.log' -SuccessExitCode 0, 1
```

`-Stream` emits `SshCommandOutput` objects with `Stream` and `Text` properties as stdout
and stderr arrive, then a `SshCommandResult` with the exit status. Text chunks may split
lines; the final result has `OutputStreamed = $true` and empty `Output`/`Error` properties.

## More tools

```powershell
# Keep a server folder in step with a local folder; only new and changed files are copied
Sync-SftpFolder -LocalPath ./site -RemotePath /var/www/site -Direction Upload -Remove -WhatIf

# Permissions, like chmod
Get-SftpPermission -Path /upload/run.sh
Set-SftpPermission -Path /upload/run.sh -Mode u+x

# Free space on the server
Get-SftpDiskSpace -Path /backup

# Reach a database that only the server can see
$tunnel = New-SshTunnel -RemoteHost db.internal -RemotePort 5432
Get-SshTunnel
$tunnel | Remove-SshTunnel
```

Add `-Verbose` to any command to see what it does, including the SSH library's own messages.

## Command reference

The commands work together in the pipeline: pipe `Get-ChildItem` into `Send-SftpFile`, or `Get-SftpFile` into `Receive-SftpFile`, `Move-SftpFile` or `Remove-SftpFile`, and pipe transfer results on to the next step. Remote paths complete with Tab, straight from the server. Paths accept wildcards; use `-LiteralPath` for names that contain `[` or `]`. Commands that change files support `-WhatIf` to preview what they would do.

See the [command reference](../README.md#command-reference) for all parameters and examples, or run `Get-Help <command> -Examples`. See [SFTP drives](sftp-drives.md) for provider paths and file objects.
