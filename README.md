# sftp

Upload, download and manage files on SFTP servers from PowerShell 7.6+.

- Log in with passwords, private keys (including PuTTY `.ppk` files), or your existing SSH config.
- Verify servers with pinned fingerprints or `known_hosts`.
- Work with rich file and transfer results in the pipeline, or browse remote files as PowerShell drives.
- Run SSH commands, forward ports, synchronize folders, and transfer with SCP when needed.

## Install

```powershell
Install-PSResource -Name sftp
```

## Quick start

Use `user@host` or a `Host` alias from `~/.ssh/config`. Your existing SSH keys are discovered automatically. On first connection, confirm the server fingerprint before trusting it.

```powershell
Connect-SftpServer deploy@sftp.example.com
try {
    Send-SftpFile -Path ./report.csv -Destination /upload
    Get-SftpFile -Path /reports
    Receive-SftpFile -Path /reports/*.csv -Destination ./FromSftp
}
finally {
    Disconnect-SftpServer
}
```

For unattended scripts, use a verified pinned fingerprint or a prepared `known_hosts` file. See [authentication and host verification](docs/guides/usage.md#getting-started) for password, key and scheduled-script examples.

## A few things you can do

Connect for a single operation, with automatic cleanup. Piped SSH commands reuse one connection:

```powershell
Send-SftpFile -HostName deploy@web01 -Path ./site.zip -Destination /var/www/
'uname -a', 'uptime' | Invoke-SshCommand -HostName deploy@web01
```

Browse a server as a drive:

```powershell
New-PSDrive -Name reports -PSProvider Sftp -Root /reports -HostName deploy@sftp.example.com
Get-ChildItem reports:
Remove-PSDrive reports
```

Preview a folder synchronization before applying changes:

```powershell
Sync-SftpFolder -LocalPath ./site -RemotePath /var/www/site -Direction Upload -Remove -WhatIf
```

Remote paths complete with Tab. Commands that change files support `-WhatIf`, and `-Verbose` shows connection and operation details.

## Documentation

- [Usage guide](docs/guides/usage.md): complete scripts, named sessions, one-shot connections, live SSH output, permissions and tunnels.
- [SFTP drives](docs/guides/sftp-drives.md): provider behavior, file objects and supported operations.
- [Command reference](docs/README.md#command-reference): parameters and examples for every command, also available through `Get-Help`.
- [Testing scripts](docs/guides/testing.md): start a local SSH/SFTP fixture without containers or an installed SSH service, plus OpenSSH interoperability checks.
- [Development](docs/guides/development.md): build, validation and dependencies.

## License

[MIT](LICENSE)
