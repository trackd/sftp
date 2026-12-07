# SFTP drives

[Documentation](../README.md) · [README](../../README.md)

## Browse remote files

The `Sftp` provider shows a folder on the server as a PowerShell drive, so the usual commands work on it:
`Get-ChildItem` (with `-Filter`, `-Recurse` and `-Depth`), `Set-Location`, `Test-Path`, `Get-Item`,
`New-Item`, `Remove-Item`, `Rename-Item`, `Move-Item`, `Get-Content` and `Set-Content` (text, or bytes
with `-AsByteStream`).

```powershell
Connect-SftpServer deploy@sftp.example.com -Name prod
New-PSDrive -Name prod -PSProvider Sftp -Root / -Session prod
Get-ChildItem prod:\var\log -Filter *.log
Set-Location prod:\upload
Get-Content prod:\etc\hostname

# A drive can also open its own connection; Remove-PSDrive closes it.
New-PSDrive -Name nas -PSProvider Sftp -Root /backup -HostName backup@nas
Remove-PSDrive nas
```

Every sftp command accepts drive paths and uses the drive's connection, whichever session is current. While
the current location is on an Sftp drive, relative paths, the default session and the default upload folder follow it.

```powershell
Get-SftpPermission -Path prod:\upload\run.sh
Set-Location prod:\var\log
Receive-SftpFile -Path app\*.log -Destination C:\Logs   # uses prod's connection
```

`Copy-Item` cannot copy between a drive on the server and a drive on your computer. Use
`Send-SftpFile` and `Receive-SftpFile`:

```powershell
Send-SftpFile -Path ./report.csv -Destination prod:\upload\
Receive-SftpFile -Path prod:\var\log\app\*.log -Destination ./Logs
```

Files come back as `SftpFileInfo` and folders as `SftpDirectoryInfo` (both are `SftpItem`), with the same
properties as local files and folders where SFTP has the information: `Name`, `FullName`, `Extension`,
`LastWriteTime`, `LastAccessTime`, `CreationTime` (SFTP does not report creation times, so this is the
modification time), `Attributes`, `Mode` and `UnixMode`; files add `Length`, `BaseName`, `DirectoryName` and
`IsReadOnly`, folders add `Parent` and `Root`. Folders also have `GetFiles()`, `GetDirectories()`,
`GetFileSystemInfos()` and `GetParent()`, which read from the server. `Get-PSDrive` shows used and free
space for Sftp drives when the server can report it.
