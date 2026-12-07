# Opt in with SFTP_TEST_OPENSSH=1. These independent-client checks are optional;
# the module and ordinary test suite do not require OpenSSH programs.
BeforeDiscovery {
    $skipOpenSsh = $env:SFTP_TEST_OPENSSH -ne '1' -or @(Get-Command ssh, sftp -ErrorAction SilentlyContinue).Count -ne 2
}

Describe 'OpenSSH client interoperability' -Tag Interop -Skip:$skipOpenSsh {
    BeforeAll {
        $testServer = & (Join-Path $PSScriptRoot 'Start-TestServer.ps1') -Root (Join-Path $TestDrive 'root')
        $options = @('-o', 'BatchMode=yes', '-o', 'StrictHostKeyChecking=accept-new', '-o', "UserKnownHostsFile=$(Join-Path $TestDrive 'known_hosts')", '-i', $testServer.KeyFile)
    }
    AfterAll {
        if ($testServer) { & (Join-Path $PSScriptRoot 'Start-TestServer.ps1') -Stop -Server $testServer }
    }

    It 'Authenticates with a generated key and executes a command' {
        $result = & ssh @options -p $testServer.Port "tester@$($testServer.HostName)" echo independent-client 2>&1
        $LASTEXITCODE | Should -Be 0 -Because ($result -join "`n")
        $result | Should -Contain 'independent-client'
    }

    It 'Transfers and renames files using the native SFTP client' {
        $source = Join-Path $TestDrive 'source.txt'
        $download = Join-Path $TestDrive 'download.txt'
        [IO.File]::WriteAllText($source, 'OpenSSH SFTP payload')
        $batch = Join-Path $TestDrive 'batch.txt'
        @(
            'mkdir /native'
            ('put "{0}" /native/input.txt' -f $source.Replace('\', '/'))
            'rename /native/input.txt /native/output.txt'
            ('get /native/output.txt "{0}"' -f $download.Replace('\', '/'))
            'rm /native/output.txt'
            'rmdir /native'
        ) | Set-Content -LiteralPath $batch
        $result = & sftp @options -P $testServer.Port -b $batch "tester@$($testServer.HostName)" 2>&1
        $LASTEXITCODE | Should -Be 0 -Because ($result -join "`n")
        [IO.File]::ReadAllText($download) | Should -BeExactly 'OpenSSH SFTP payload'
        Test-Path -LiteralPath (Join-Path $testServer.Root 'native') | Should -BeFalse
    }

    It 'Preserves transfer data through repeated OpenSSH rekeys' {
        $source = Join-Path $TestDrive 'rekey-source.bin'
        $download = Join-Path $TestDrive 'rekey-download.bin'
        [IO.File]::WriteAllBytes($source, [Security.Cryptography.RandomNumberGenerator]::GetBytes(512KB))
        $batch = Join-Path $TestDrive 'rekey-batch.txt'
        @(
            ('put "{0}" /rekey.bin' -f $source.Replace('\', '/'))
            ('get /rekey.bin "{0}"' -f $download.Replace('\', '/'))
            'rm /rekey.bin'
        ) | Set-Content -LiteralPath $batch
        $clientPath = (Get-Command sftp -CommandType Application | Select-Object -First 1).Source
        $startInfo = [Diagnostics.ProcessStartInfo]::new($clientPath)
        $startInfo.UseShellExecute = $false
        $startInfo.RedirectStandardOutput = $true
        $startInfo.RedirectStandardError = $true
        foreach ($argument in ($options + @('-vv', '-o', 'RekeyLimit=16K', '-P', "$($testServer.Port)", '-b', $batch, "tester@$($testServer.HostName)"))) {
            $startInfo.ArgumentList.Add($argument)
        }
        $client = [Diagnostics.Process]::Start($startInfo)
        try {
            $stdout = $client.StandardOutput.ReadToEndAsync()
            $stderr = $client.StandardError.ReadToEndAsync()
            $client.WaitForExit(30000) | Should -BeTrue -Because 'the rekey transfer must finish within 30 seconds'
            $diagnostics = $stderr.GetAwaiter().GetResult()
            $null = $stdout.GetAwaiter().GetResult()
            $client.ExitCode | Should -Be 0 -Because $diagnostics
            ([regex]::Matches($diagnostics, 'SSH2_MSG_NEWKEYS received')).Count | Should -BeGreaterThan 2
        }
        finally {
            if (-not $client.HasExited) { $client.Kill($true); $client.WaitForExit() }
            $client.Dispose()
        }
        (Get-FileHash -LiteralPath $download).Hash | Should -Be (Get-FileHash -LiteralPath $source).Hash
    }
}
