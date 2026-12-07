# Documentation

[Back to the README](../README.md)

## Guides

| Guide | Covers |
| --- | --- |
| [Using sftp](guides/usage.md) | Authentication, host verification, transfers, pipelines, named sessions, one-shot commands, streaming, permissions and tunnels |
| [SFTP drives](guides/sftp-drives.md) | Provider paths, relative paths, supported commands, file objects and limitations |
| [Testing scripts](guides/testing.md) | Local fixtures, supported protocol behavior and OpenSSH comparisons |
| [Development](guides/development.md) | Build requirements, validation, documentation and bundled dependencies |

## Command reference

| Command | What it does |
|---|---|
| [`Get-SshHostKey`](en-US/Get-SshHostKey.md) | Shows a server's host key fingerprint |
| [`Connect-SftpServer`](en-US/Connect-SftpServer.md) | Connects and logs in |
| [`Disconnect-SftpServer`](en-US/Disconnect-SftpServer.md) | Closes the connection |
| [`Get-SftpSession`](en-US/Get-SftpSession.md) | Lists open connections |
| [`Get-SftpFile`](en-US/Get-SftpFile.md) | Lists files and folders on the server |
| [`Send-SftpFile`](en-US/Send-SftpFile.md) | Uploads files |
| [`Receive-SftpFile`](en-US/Receive-SftpFile.md) | Downloads files |
| [`Move-SftpFile`](en-US/Move-SftpFile.md) | Moves or renames files on the server |
| [`Remove-SftpFile`](en-US/Remove-SftpFile.md) | Deletes files on the server |
| [`New-SftpDirectory`](en-US/New-SftpDirectory.md) | Creates folders on the server |
| [`Test-SftpPath`](en-US/Test-SftpPath.md) | Checks whether a file or folder exists |
| [`Get-SftpContent`](en-US/Get-SftpContent.md) / [`Set-SftpContent`](en-US/Set-SftpContent.md) | Reads and writes text files on the server |
| [`Invoke-SshCommand`](en-US/Invoke-SshCommand.md) | Runs a command on the server |
| [`Send-ScpFile`](en-US/Send-ScpFile.md) / [`Receive-ScpFile`](en-US/Receive-ScpFile.md) | Uploads and downloads with SCP |
| [`Sync-SftpFolder`](en-US/Sync-SftpFolder.md) | Mirrors a folder up to the server or down from it |
| [`Get-SftpPermission`](en-US/Get-SftpPermission.md) / [`Set-SftpPermission`](en-US/Set-SftpPermission.md) | Shows and changes file permissions |
| [`Get-SftpDiskSpace`](en-US/Get-SftpDiskSpace.md) | Shows free space on the server |
| [`New-SshTunnel`](en-US/New-SshTunnel.md) / [`Get-SshTunnel`](en-US/Get-SshTunnel.md) / [`Remove-SshTunnel`](en-US/Remove-SshTunnel.md) | Forwards local ports through the server |
| [`New-PSDrive -PSProvider Sftp`](guides/sftp-drives.md) | Shows a server folder as a drive |
| [`Start-SftpTestServer`](en-US/Start-SftpTestServer.md) / [`Stop-SftpTestServer`](en-US/Stop-SftpTestServer.md) | Starts and stops a local test fixture |

Use `Get-Help <command> -Examples` or `Get-Help <command> -Full` inside PowerShell.
