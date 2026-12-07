---
document type: cmdlet
external help file: sftp.dll-Help.xml
HelpUri: ''
Locale: en-US
Module Name: sftp
ms.date: 12-07-2026
PlatyPS schema version: 2024-05-01
title: Stop-SftpTestServer
---

# Stop-SftpTestServer

## SYNOPSIS

Stops local SFTP test servers.

## SYNTAX

### __AllParameterSets

```
Stop-SftpTestServer [-Server] <SftpTestServer[]> [-WhatIf] [-Confirm] [<CommonParameters>]
```

## ALIASES

None.

## DESCRIPTION

Stops a server returned by Start-SftpTestServer, closes its listener and disconnects its clients. Repeated stops are harmless. Root contents are preserved. No objects are returned.

## EXAMPLES

### Stop a server

```powershell
$server = Start-SftpTestServer
Stop-SftpTestServer -Server $server
```

### Stop servers through the pipeline

```powershell
$first = Start-SftpTestServer
$second = Start-SftpTestServer
$first, $second | Stop-SftpTestServer
```

### Preview stopping a server

```powershell
$server = Start-SftpTestServer
$server | Stop-SftpTestServer -WhatIf
$server | Stop-SftpTestServer
```
## PARAMETERS

### -Server

One or more server objects returned by Start-SftpTestServer. Accepts pipeline input.

```yaml
Type: sftp.SftpTestServer[]
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: 0
  IsRequired: true
  ValueFromPipeline: true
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

### sftp.SftpTestServer

Server handles returned by Start-SftpTestServer.

## OUTPUTS

### System.Void

None.

## NOTES

The server object also implements IDisposable. Calling Dispose() stops it immediately. Neither stopping method deletes root contents.

## RELATED LINKS

[Start-SftpTestServer](Start-SftpTestServer.md)
