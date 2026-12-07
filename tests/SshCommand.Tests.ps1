[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingConvertToSecureStringWithPlainText', '', Justification = 'These are disposable, randomly generated test-account credentials and key passphrases.')]
param()

BeforeAll {
    Import-Module (Join-Path $PSScriptRoot '../output/sftp.psd1') -Force
    if ($env:SFTP_TEST_SSH_PORT) {
        $sshServer = [pscustomobject]@{
            HostName = $env:SFTP_TEST_HOST
            Port = [int]$env:SFTP_TEST_SSH_PORT
            UserName = $env:SFTP_TEST_USER
            Password = $env:SFTP_TEST_PASSWORD
            EncryptedKeyFile = $env:SFTP_TEST_ENCRYPTED_KEYFILE
            KeyPassphrase = $env:SFTP_TEST_KEY_PASSPHRASE
            Fingerprint = (Get-SshHostKey -HostName $env:SFTP_TEST_HOST -Port ([int]$env:SFTP_TEST_SSH_PORT)).Fingerprint
            Process = $null
        }
    }
    else {
        $sshServer = & (Join-Path $PSScriptRoot 'Start-TestServer.ps1') -NoSftp
    }
    $sftpServer = & (Join-Path $PSScriptRoot 'Start-TestServer.ps1')
    $credential = [pscredential]::new($sshServer.UserName, (ConvertTo-SecureString $sshServer.Password -AsPlainText -Force))
    $sshConnect = @{ HostName = $sshServer.HostName; Port = $sshServer.Port; Credential = $credential; HostKeyFingerprint = $sshServer.Fingerprint }
    $sftpCredential = [pscredential]::new($sftpServer.UserName, (ConvertTo-SecureString $sftpServer.Password -AsPlainText -Force))
    $existing = Connect-SftpServer -HostName $sftpServer.HostName -Port $sftpServer.Port -Credential $sftpCredential -HostKeyFingerprint $sftpServer.Fingerprint -Name existing-ssh
}

AfterAll {
    if ($existing) { Disconnect-SftpServer -Session $existing }
    if ($sshServer.Process) { & (Join-Path $PSScriptRoot 'Start-TestServer.ps1') -Stop -Server $sshServer }
    if ($sftpServer) { & (Join-Path $PSScriptRoot 'Start-TestServer.ps1') -Stop -Server $sftpServer }
}

Describe 'One-shot SSH commands' -Tag Integration {
    It 'Accepts configured exit codes and preserves the default policy' {
        $result = Invoke-SshCommand @sshConnect -Command 'exit 7' -SuccessExitCode 0, 7 -ErrorAction Stop
        $result.Success | Should -BeTrue
        $result.SuccessExitCode | Should -Be @(0, 7)
        $result.ExitStatus | Should -Be 7
        { Invoke-SshCommand @sshConnect -Command 'exit 0' -SuccessExitCode 7 -ErrorAction Stop } |
            Should -Throw -ErrorId 'CommandFailed,sftp.Commands.InvokeSshCommandCommand'
    }

    It 'Streams Unicode stdout and stderr before completion without duplicating output' {
        $text = if ($env:SFTP_TEST_SSH_PORT) { "printf 'ready café 🌍\n'; printf 'warning café 🌍\n' >&2; sleep 3; printf 'done\n'" } else { 'stream-test' }
        $timer = [Diagnostics.Stopwatch]::StartNew()
        $firstArrival = [Collections.Generic.List[double]]::new()
        $events = @(Invoke-SshCommand @sshConnect -Command $text -Stream | ForEach-Object {
            if ($_ -is [sftp.SshCommandOutput] -and $firstArrival.Count -eq 0) { $firstArrival.Add($timer.Elapsed.TotalSeconds) }
            $_
        })
        $firstArrival.Count | Should -Be 1
        $firstArrival[0] | Should -BeLessThan 2.5
        (($events | Where-Object Stream -EQ StandardOutput).Text -join '') | Should -Be "ready café 🌍`ndone`n"
        (($events | Where-Object Stream -EQ StandardError).Text -join '') | Should -Be "warning café 🌍`n"
        $events[-1] | Should -BeOfType ([sftp.SshCommandResult])
        $events[-1].Success | Should -BeTrue
        $events[-1].OutputStreamed | Should -BeTrue
        $events[-1].Output | Should -Be ''
        $events[-1].Error | Should -Be ''
        @(Get-SftpSession).Count | Should -Be 1
    }

    It 'Releases a streaming connection when the consumer stops reading' {
        $owned = [Collections.Generic.List[object]]::new()
        $text = if ($env:SFTP_TEST_SSH_PORT) { 'echo ready; sleep 3; echo done' } else { 'stream-test' }
        $null = Invoke-SshCommand @sshConnect -Command $text -Stream | ForEach-Object {
            $owned.Add((Get-SftpSession -Name $_.SessionName))
            $_
        } | Select-Object -First 1
        $owned.Count | Should -Be 1
        $owned[0].IsConnected | Should -BeFalse
        @(Get-SftpSession).Count | Should -Be 1
    }

    It 'Times out streaming commands and returns summaries for silent commands' {
        { Invoke-SshCommand @sshConnect -Command 'sleep 3' -Stream -Timeout 1 -ErrorAction Stop } |
            Should -Throw -ErrorId 'CommandTimedOut,sftp.Commands.InvokeSshCommandCommand'
        $result = @(Invoke-SshCommand @sshConnect -Command 'exit 7' -Stream -SuccessExitCode 7 -ErrorAction Stop)
        $result.Count | Should -Be 1
        $result[0].Success | Should -BeTrue
        @(Get-SftpSession).Count | Should -Be 1
    }

    It 'Authenticates using an in-memory encrypted key' {
        $key = ConvertTo-SecureString (Get-Content $sshServer.EncryptedKeyFile -Raw) -AsPlainText -Force
        $passphrase = ConvertTo-SecureString $sshServer.KeyPassphrase -AsPlainText -Force
        $result = Invoke-SshCommand -HostName $sshServer.HostName -Port $sshServer.Port -UserName $sshServer.UserName -PrivateKey $key -KeyPassphrase $passphrase -IgnoreSshConfig -ConnectTimeout 5 -KeepAliveInterval 1 -HostKeyFingerprint $sshServer.Fingerprint -Command 'echo memory-key'
        $result.Output | Should -Be "memory-key`n"
        $result.Success | Should -BeTrue
    }

    It 'Resolves one-shot aliases from an explicit SSH config and honors overrides' {
        $configPath = Join-Path $TestDrive 'ssh_config'
        @"
Host test-alias
    HostName $($sshServer.HostName)
    Port $($sshServer.Port)
    User $($sshServer.UserName)
    ConnectTimeout 5
    ServerAliveInterval 1
"@ | Set-Content $configPath
        $result = Invoke-SshCommand -HostName test-alias -ConfigFile $configPath -Credential $credential -HostKeyFingerprint $sshServer.Fingerprint -Command 'echo config'
        $result.Output | Should -Be "config`n"
        $result = Invoke-SshCommand @sshConnect -ConfigFile $configPath -IgnoreSshConfig -ConnectTimeout 5 -KeepAliveInterval 0 -Command 'echo overrides'
        $result.Output | Should -Be "overrides`n"
        { Invoke-SshCommand -ConfigFile $configPath -Command 'echo invalid' -ErrorAction Stop } |
            Should -Throw -ErrorId 'HostNameRequired,sftp.Commands.InvokeSshCommandCommand'
    }

    It 'Runs on an SSH-only server without opening SFTP or changing the current session' {
        { Connect-SftpServer @sshConnect -ErrorAction Stop } | Should -Throw
        $before = @(Get-SftpSession).Count
        $result = Invoke-SshCommand @sshConnect -Command 'echo direct-ssh'
        $result.Output | Should -Be "direct-ssh`n"
        $result.ExitStatus | Should -Be 0
        $result.Success | Should -BeTrue
        @(Get-SftpSession).Count | Should -Be $before
        (Get-SftpSession | Where-Object IsCurrent).Name | Should -Be 'existing-ssh'
    }

    It 'Reuses one temporary connection across pipeline commands and closes it afterwards' {
        $owned = [Collections.Generic.List[object]]::new()
        $results = 'echo first', 'echo second' | Invoke-SshCommand @sshConnect | ForEach-Object {
            $owned.Add((Get-SftpSession -Name $_.SessionName))
            $_
        }
        $results.Output | Should -Be @("first`n", "second`n")
        $owned.Count | Should -Be 2
        [object]::ReferenceEquals($owned[0], $owned[1]) | Should -BeTrue
        $owned[0].IsConnected | Should -BeFalse
        @(Get-SftpSession).Count | Should -Be 1
    }

    It 'Retains explicit and current session execution' {
        (Invoke-SshCommand -Session $existing -Command 'echo explicit').Output | Should -Be "explicit`n"
        (Invoke-SshCommand -Command 'echo current').Output | Should -Be "current`n"
        $existing.IsConnected | Should -BeTrue
    }

    It 'Authenticates with an encrypted key on an SSH-only endpoint' {
        $passphrase = ConvertTo-SecureString $sshServer.KeyPassphrase -AsPlainText -Force
        $result = Invoke-SshCommand -HostName $sshServer.HostName -Port $sshServer.Port -UserName $sshServer.UserName -KeyFile $sshServer.EncryptedKeyFile -KeyPassphrase $passphrase -HostKeyFingerprint $sshServer.Fingerprint -Command 'echo key-login'
        $result.Output | Should -Be "key-login`n"
        $result.Success | Should -BeTrue
        @(Get-SftpSession).Count | Should -Be 1
    }

    It 'Returns failed command results and continues unless ErrorAction stops the pipeline' {
        $results = Invoke-SshCommand @sshConnect -Command 'exit 7', 'echo next' -ErrorAction SilentlyContinue -ErrorVariable commandErrors
        $results.Count | Should -Be 2
        $results[0].ExitStatus | Should -Be 7
        $results[0].Success | Should -BeFalse
        $results[1].Output | Should -Be "next`n"
        $commandErrors.Count | Should -Be 1
        $commandErrors[0].FullyQualifiedErrorId | Should -Be 'CommandFailed,sftp.Commands.InvokeSshCommandCommand'
        @(Get-SftpSession).Count | Should -Be 1
    }

    It 'Closes the temporary connection on ErrorAction Stop' {
        $owned = [Collections.Generic.List[object]]::new()
        {
            Invoke-SshCommand @sshConnect -Command 'echo before', 'exit 7' -ErrorAction Stop | ForEach-Object {
                $owned.Add((Get-SftpSession -Name $_.SessionName))
            }
        } | Should -Throw -ErrorId 'CommandFailed,sftp.Commands.InvokeSshCommandCommand'
        $owned.Count | Should -Be 2
        $owned[0].IsConnected | Should -BeFalse
        @(Get-SftpSession).Count | Should -Be 1
    }

    It 'Closes the temporary connection when the consumer stops reading early' {
        $owned = [Collections.Generic.List[object]]::new()
        $first = 'echo first', 'echo second' | Invoke-SshCommand @sshConnect | ForEach-Object {
            $owned.Add((Get-SftpSession -Name $_.SessionName))
            $_
        } | Select-Object -First 1
        $first.Output | Should -Be "first`n"
        $owned.Count | Should -Be 1
        $owned[0].IsConnected | Should -BeFalse
        @(Get-SftpSession).Count | Should -Be 1
    }

    It 'Closes the temporary connection when an active pipeline is stopped (Stream=<Streaming>)' -TestCases @(@{ Streaming = $false }, @{ Streaming = $true }) {
        param($Streaming)
        $worker = [Management.Automation.PowerShell]::Create()
        $output = [Management.Automation.PSDataCollection[Management.Automation.PSObject]]::new()
        try {
            $null = $worker.AddScript(@'
param($modulePath, $connection, $streaming)
Import-Module $modulePath -Force
'echo ready', 'sleep 5' | Invoke-SshCommand @connection -Stream:$streaming | ForEach-Object {
    if ($_ -is [sftp.SshCommandResult]) { Get-SftpSession -Name $_.SessionName }
}
'@).AddArgument((Join-Path $PSScriptRoot '../output/sftp.psd1')).AddArgument($sshConnect).AddArgument($Streaming)
            $invocation = $worker.BeginInvoke[Management.Automation.PSObject, Management.Automation.PSObject]($null, $output)
            $deadline = [DateTime]::UtcNow.AddSeconds(10)
            while ($output.Count -eq 0 -and -not $invocation.IsCompleted -and [DateTime]::UtcNow -lt $deadline) {
                Start-Sleep -Milliseconds 20
            }
            $output.Count | Should -Be 1
            $owned = $output[0]
            $owned.IsConnected | Should -BeTrue
            $worker.Stop()
            { $worker.EndInvoke($invocation) } | Should -Throw
            $worker.InvocationStateInfo.State | Should -Be 'Stopped'
            $owned.IsConnected | Should -BeFalse
            $existing.IsConnected | Should -BeTrue
        }
        finally {
            $worker.Dispose()
            $output.Dispose()
        }
    }

    It 'Does not execute commands under WhatIf and releases the temporary connection' {
        $result = Invoke-SshCommand @sshConnect -Command 'exit 9' -WhatIf -ErrorVariable commandErrors
        $result | Should -BeNullOrEmpty
        $commandErrors | Should -BeNullOrEmpty
        @(Get-SftpSession).Count | Should -Be 1
        $existing.IsConnected | Should -BeTrue
    }

    It 'Reports command timeouts and releases the temporary connection' {
        { Invoke-SshCommand @sshConnect -Command 'sleep 2' -Timeout 1 -ErrorAction Stop } |
            Should -Throw -ErrorId 'CommandTimedOut,sftp.Commands.InvokeSshCommandCommand'
        @(Get-SftpSession).Count | Should -Be 1
        $existing.IsConnected | Should -BeTrue
    }

    It 'Rejects connection conflicts before executing commands' {
        { Invoke-SshCommand @sshConnect -Session $existing -Command 'echo bad' -ErrorAction Stop } |
            Should -Throw -ErrorId 'SessionAndHostName,sftp.Commands.InvokeSshCommandCommand'
        { Invoke-SshCommand -Port 2222 -Command 'echo bad' -ErrorAction Stop } |
            Should -Throw -ErrorId 'HostNameRequired,sftp.Commands.InvokeSshCommandCommand'
        { Invoke-SshCommand @sshConnect -UserName tester -Command 'echo bad' -ErrorAction Stop } |
            Should -Throw -ErrorId 'CredentialAndUserName,sftp.Commands.InvokeSshCommandCommand'
        @(Get-SftpSession).Count | Should -Be 1
    }

    It 'Preserves host-key verification and cleans up a failed connection' {
        { Invoke-SshCommand -HostName $sshServer.HostName -Port $sshServer.Port -Credential $credential -HostKeyFingerprint ('SHA256:' + ('A' * 43)) -Command 'echo bad' -ErrorAction Stop } |
            Should -Throw -ErrorId 'HostKeyMismatch,sftp.Commands.InvokeSshCommandCommand'
        @(Get-SftpSession).Count | Should -Be 1
        $existing.IsConnected | Should -BeTrue
    }
}
