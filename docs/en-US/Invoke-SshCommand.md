---
document type: cmdlet
external help file: sftp.dll-Help.xml
HelpUri: ''
Locale: en-US
Module Name: sftp
ms.date: 12-07-2026
PlatyPS schema version: 2024-05-01
title: Invoke-SshCommand
---

# Invoke-SshCommand

## SYNOPSIS

Runs a command on the server over SSH.

## SYNTAX

### __AllParameterSets

```
Invoke-SshCommand [-Command] <string[]> [-Timeout <int>] [-Stream] [-SuccessExitCode <int[]>]
 [-HostName <string>] [-Port <int>] [-Credential <pscredential>] [-UserName <string>]
 [-KeyFile <string[]>] [-PrivateKey <securestring[]>] [-KeyPassphrase <securestring>]
 [-HostKeyFingerprint <string[]>] [-KnownHostsFile <string>] [-SkipHostKeyCheck]
 [-ConfigFile <string>] [-IgnoreSshConfig] [-ConnectTimeout <int>] [-KeepAliveInterval <int>]
 [-Session <SftpSession>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

## ALIASES

None.

## DESCRIPTION

Runs a command on the server, using the same login and host key check as the session, and returns what it printed, any error text and its exit code. A command that fails (exit code outside -SuccessExitCode, which defaults to 0) also writes an error, so -ErrorAction Stop works as usual. The command runs in the user's login shell on the server, as if typed after ssh user@host.

Supply -HostName to connect for this invocation without first calling Connect-SftpServer.
The temporary SSH connection is reused for every command in the pipeline and closed on
completion, failure or cancellation. It does not require the server's SFTP subsystem,
and it does not change your current session. Without -HostName, the existing explicit
or current session is used as before. Use either -HostName or -Session.

## EXAMPLES

### Run a command

```powershell
Invoke-SshCommand -Command 'df -h /data'
```

### Show only the output

```powershell
(Invoke-SshCommand -Command 'uptime').Output
```

### Run several commands and stop at the first failure

```powershell
'systemctl restart importer', 'systemctl is-active importer' | Invoke-SshCommand -ErrorAction Stop
```

### Run a command without an existing session

```powershell
Invoke-SshCommand -HostName server.example.com -Credential $credential -KnownHostsFile ~/.ssh/known_hosts -Command 'uptime'
```

### Reuse one temporary connection for a pipeline

```powershell
'uname -a', 'uptime' | Invoke-SshCommand -HostName deploy@web01 -KeyFile ~/.ssh/id_ed25519
```

### Stream output during execution

```powershell
Invoke-SshCommand -HostName web01 -Command 'journalctl -f' -Stream -Timeout 60
```

Streamed objects have Command, SessionName, Stream (StandardOutput or StandardError), and Text properties. Text contains chunks rather than complete lines. Ordering is preserved within each stream; relative ordering between stdout and stderr is not guaranteed. Default display adds formatting; use the Text property to reconstruct exact output. Stopping the pipeline cancels the command and releases any temporary connection.

### Accept an additional exit code

```powershell
Invoke-SshCommand -Command 'grep needle /var/log/app.log' -SuccessExitCode 0, 1
```

## PARAMETERS

### -Command

The command to run, as you would type it in the server's shell. Accepts pipeline input.

```yaml
Type: System.String[]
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

### -Session

The session to use: the object from Connect-SftpServer, or its name. By default the session the piped files came from is used, then the session of the Sftp drive in the path or of the current location, otherwise the most recent connection.

```yaml
Type: sftp.SftpSession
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

### -Timeout

Seconds to wait for each command before stopping it. The default, 0, waits as long as needed.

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

### -HostName

Connect to this server for this command only, instead of using an open session. Accepts a name, an IP address, user@host or a Host alias from ~/.ssh/config, the same as Connect-SftpServer. The connection is closed when the command finishes, fails or is stopped, and does not become the current session.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases:
- ComputerName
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

The server port, with -HostName. Defaults to the port in ~/.ssh/config, or 22.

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

### -Credential

User name and password, with -HostName.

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

### -UserName

The user name for key login, with -HostName. Defaults to the user in -HostName or ~/.ssh/config, or your local user name.

```yaml
Type: System.String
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

### -KeyFile

Private key files, with -HostName. Without it, the keys from ~/.ssh/config and the default keys in ~/.ssh are tried.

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

### -KeyPassphrase

The passphrase for encrypted private keys, with -HostName.

```yaml
Type: System.Security.SecureString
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

### -HostKeyFingerprint

Accepted host key fingerprints, with -HostName. Without a host key option, ~/.ssh/known_hosts is used, as with Connect-SftpServer.

```yaml
Type: System.String[]
DefaultValue: ''
SupportsWildcards: false
Aliases:
- Fingerprint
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

### -KnownHostsFile

An OpenSSH known_hosts file to check the host key against, with -HostName.

```yaml
Type: System.String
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

### -SkipHostKeyCheck

Accept any host key, with -HostName. Only for testing: you cannot tell whether you reached the real server.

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

### -PrivateKey

The private key itself, as a secure string, for example from a secret vault. Use instead of -KeyFile.

```yaml
Type: System.Security.SecureString[]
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

### -ConfigFile

The OpenSSH client config file to read. The default is ~/.ssh/config.

```yaml
Type: System.String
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

### -IgnoreSshConfig

Do not read ~/.ssh/config.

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

### -ConnectTimeout

How many seconds to wait for the server. The default is 30.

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

### -KeepAliveInterval

Sends a keep-alive message every this many seconds, so long idle connections are not dropped. The default, 0, sends none.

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

### -Stream

Emit decoded stdout and stderr text chunks during execution, followed by a result with OutputStreamed set to true and empty Output and Error properties.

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

### -SuccessExitCode

Exit codes considered successful. Defaults to zero. Other codes emit CommandFailed errors; a signal never counts as success.

```yaml
Type: System.Int32[]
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

## INPUTS

### System.String

Commands to run.

### System.String[]

Commands to run.

## OUTPUTS

### sftp.SshCommandResult

The command, its output, error text, exit code and duration.

### sftp.SshCommandOutput

Decoded stdout or stderr chunks when -Stream is specified. The final SshCommandResult carries the exit status and success policy without duplicating text.

## NOTES

## RELATED LINKS

- [sftp documentation](https://github.com/trackd/sftp)

