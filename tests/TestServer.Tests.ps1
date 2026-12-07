[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingConvertToSecureStringWithPlainText', '', Justification = 'This fixture deliberately uses a disposable, local test password.')]
param()

BeforeAll {
    Import-Module (Join-Path $PSScriptRoot '../output/sftp.psd1') -Force
}

Describe 'Consumer SFTP test server' {
    It 'Runs a script against an isolated server and preserves its results after stopping' {
        $root = Join-Path $TestDrive 'fixture'
        $server = Start-SftpTestServer -Root $root
        $session = $null
        try {
            $session = Connect-SftpServer -HostName $server.HostName -Port $server.Port -Credential $server.Credential -HostKeyFingerprint $server.HostKeyFingerprint
            Set-SftpContent -Session $session -Path /result.txt -Value 'script output'
            (Get-SftpContent -Session $session -Path /result.txt) | Should -Be 'script output'
            $server | Stop-SftpTestServer -WhatIf
            $server.IsRunning | Should -BeTrue
        }
        finally {
            if ($session) { Disconnect-SftpServer -Session $session }
            $server | Stop-SftpTestServer
        }
        $server.IsRunning | Should -BeFalse
        (Get-Content -LiteralPath (Join-Path $root 'result.txt')) | Should -Be 'script output'
        { $server | Stop-SftpTestServer } | Should -Not -Throw
    }

    It 'Creates no root or listener under WhatIf' {
        $root = Join-Path $TestDrive 'whatif'
        $result = Start-SftpTestServer -Root $root -WhatIf
        $result | Should -BeNullOrEmpty
        Test-Path -LiteralPath $root | Should -BeFalse
    }

    It 'Uses supplied credentials and exposes disabled extension behavior' {
        $credential = [pscredential]::new('script-user', (ConvertTo-SecureString 'test-password' -AsPlainText -Force))
        $server = Start-SftpTestServer -Root (Join-Path $TestDrive 'extensions') -Credential $credential -NoStatVfs -NoPosixRename
        $session = $null
        try {
            $server.UserName | Should -Be 'script-user'
            $session = Connect-SftpServer -HostName $server.HostName -Port $server.Port -Credential $credential -HostKeyFingerprint $server.HostKeyFingerprint
            Set-SftpContent -Session $session -Path /before -Value 'data'
            Move-SftpFile -Session $session -Path /before -Destination /after
            Test-SftpPath -Session $session -Path /after | Should -BeTrue
            { Get-SftpDiskSpace -Session $session -Path / -ErrorAction Stop } | Should -Throw
        }
        finally {
            if ($session) { Disconnect-SftpServer -Session $session }
            $server.Dispose()
        }
    }

    It 'Accepts an authorized public key without using password authentication' {
        $keyFixture = & (Join-Path $PSScriptRoot 'Start-TestServer.ps1') -Root (Join-Path $TestDrive 'key-generator')
        $server = $null
        $session = $null
        try {
            $server = Start-SftpTestServer -Root (Join-Path $TestDrive 'keys') -AuthorizedKeyFile "$($keyFixture.KeyFile).pub"
            $session = Connect-SftpServer -HostName $server.HostName -Port $server.Port -UserName $server.UserName -KeyFile $keyFixture.KeyFile -HostKeyFingerprint $server.HostKeyFingerprint -IgnoreSshConfig
            Set-SftpContent -Session $session -Path /key.txt -Value 'key authenticated'
            Get-SftpContent -Session $session -Path /key.txt | Should -Be 'key authenticated'
        }
        finally {
            if ($session) { Disconnect-SftpServer -Session $session }
            if ($server) { $server.Dispose() }
            & (Join-Path $PSScriptRoot 'Start-TestServer.ps1') -Stop -Server $keyFixture
        }
    }

    It 'Rejects linked fixture paths without accessing their contents' {
        $outside = Join-Path $TestDrive 'outside'
        $root = Join-Path $TestDrive 'links'
        $null = New-Item -ItemType Directory -Path $outside, $root
        [IO.File]::WriteAllText((Join-Path $outside 'sentinel'), 'outside')
        $linkType = if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }
        $link = Join-Path $root 'escape'
        $null = New-Item -ItemType $linkType -Path $link -Target $outside
        { Start-SftpTestServer -Root $link -ErrorAction Stop } | Should -Throw -ErrorId 'SftpTestServerStartFailed,sftp.Commands.StartSftpTestServerCommand'
        $server = Start-SftpTestServer -Root $root
        $session = $null
        try {
            $session = Connect-SftpServer -HostName $server.HostName -Port $server.Port -Credential $server.Credential -HostKeyFingerprint $server.HostKeyFingerprint
            { Get-SftpContent -Session $session -Path /escape/sentinel -ErrorAction Stop } | Should -Throw
            [IO.File]::ReadAllText((Join-Path $outside 'sentinel')) | Should -Be 'outside'
        }
        finally {
            if ($session) { Disconnect-SftpServer -Session $session }
            $server.Dispose()
        }
    }
}
