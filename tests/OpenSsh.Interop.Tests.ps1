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
}
