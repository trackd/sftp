---
document type: cmdlet
external help file: sftp.dll-Help.xml
HelpUri: ''
Locale: en-US
Module Name: sftp
ms.date: 12-07-2026
PlatyPS schema version: 2024-05-01
title: Start-SftpTestServer
---

# Start-SftpTestServer

## SYNOPSIS

Starts a local SFTP server for testing scripts.

## SYNTAX

### __AllParameterSets

```
Start-SftpTestServer [[-Root] <string>] [-Port <int>] [-Credential <pscredential>]
 [-AuthorizedKeyFile <string[]>] [-NoPosixRename] [-NoStatVfs] [-WhatIf] [-Confirm]
 [<CommonParameters>]
```

## ALIASES

None.

## DESCRIPTION

Starts an in-process, loopback-only SSH/SFTP v3 test fixture. No Docker, SSH service, ssh-keygen or .NET SDK is required by module consumers. By default it creates a temporary root directory, a random password for tester, an ephemeral host key and an available port. The returned object exposes HostName, Port, Root, Credential, HostKeyFingerprint and IsRunning. Stop it in a finally block with Stop-SftpTestServer or Dispose(). Files are preserved after stopping, including files in an automatically created root.

## EXAMPLES

### Connect a script to a temporary server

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

### Expose an existing fixture directory

```powershell
$server = Start-SftpTestServer -Root ./fixtures -Port 2222
$server.Root
$server | Stop-SftpTestServer
```

### Test a server without OpenSSH extensions

```powershell
$server = Start-SftpTestServer -NoPosixRename -NoStatVfs
$server | Stop-SftpTestServer
```
## PARAMETERS

### -AuthorizedKeyFile

Literal local paths to OpenSSH public key files for the test account. Only ECDSA nistp256 keys are supported. Password authentication remains available.

```yaml
Type: System.String[]
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Credential

The single test account. Defaults to tester with a cryptographically random password. The returned Credential can be passed directly to Connect-SftpServer.

```yaml
Type: System.Management.Automation.PSCredential
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -NoPosixRename

Omits posix-rename@openssh.com so scripts can exercise the standard rename fallback.

```yaml
Type: System.Management.Automation.SwitchParameter
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -NoStatVfs

Omits statvfs@openssh.com so scripts can exercise servers without disk-space reporting. Otherwise the server returns fixed test values.

```yaml
Type: System.Management.Automation.SwitchParameter
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Port

Loopback TCP port. Zero selects an available port; this is the default.

```yaml
Type: System.Int32
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Root

Local directory exposed as the remote root. Created if needed. Defaults to a new temporary directory. Files are never automatically deleted.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: 0
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### CommonParameters

This cmdlet supports the common parameters: -Debug, -ErrorAction, -ErrorVariable,
-InformationAction, -InformationVariable, -OutBuffer, -OutVariable, -PipelineVariable,
-ProgressAction, -Verbose, -WarningAction, and -WarningVariable. For more information, see
[about_CommonParameters](https://go.microsoft.com/fwlink/?LinkID=113216).

## INPUTS

## OUTPUTS

### sftp.SftpTestServer

A disposable server handle with HostName, Port, Root, Credential, HostKeyFingerprint and IsRunning.

## NOTES

Test use only. Implements a limited algorithm suite and one virtual owner (uid/gid 1000). SFTP owner permission bits are enforced; host filesystem ACLs also apply. Symlinks and reparse points are rejected. SCP and a small set of canned SSH commands remain test fixtures, not a general shell. Disk-space values are synthetic. Host filesystem case sensitivity applies. This is not a production SSH server or a security sandbox; use an isolated fixture directory. Validate interoperability separately against OpenSSH. See README.md for the supported subset.

## RELATED LINKS

[Stop-SftpTestServer](Stop-SftpTestServer.md)
