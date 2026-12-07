<#
.SYNOPSIS
Compare the embedded SFTP server with an isolated Linux OpenSSH implementation.
.DESCRIPTION
Builds the module, starts a pinned OpenSSH container, authorizes a generated fixture
key, runs raw SFTP differential tests and portable module integration tests. Removes
only its own container and restores environment variables even when tests fail.
Requires a running Docker or Podman engine, the .NET SDK and the OpenSSH ssh client.
These are verification dependencies; module consumers do not need them.
.PARAMETER ContainerEngine
Docker or Podman. Auto prefers Podman when available.
.PARAMETER SkipModuleTests
Run only the differential wire tests, for focused protocol development.
.EXAMPLE
pwsh -NoProfile -File ./tests/Invoke-OpenSshConformance.ps1 -ContainerEngine Podman
.EXAMPLE
pwsh -NoProfile -File ./tests/Invoke-OpenSshConformance.ps1 -ContainerEngine Docker -SkipModuleTests
.OUTPUTS
Test reports under artifacts/test-results and the measured OpenSSH version.
.NOTES
The account has uid/gid 1000, an OpenSSH chroot and the default 0022 umask.
#>
[CmdletBinding()]
param(
    [ValidateSet('Auto', 'Docker', 'Podman')]
    [string]$ContainerEngine = 'Auto',
    [switch]$SkipModuleTests
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$sshCommand = Get-Command ssh -CommandType Application -ErrorAction Stop | Select-Object -First 1
$engineName = if ($ContainerEngine -eq 'Auto') {
    if (Get-Command podman -CommandType Application -ErrorAction SilentlyContinue) { 'podman' } else { 'docker' }
} else { $ContainerEngine.ToLowerInvariant() }
$engine = (Get-Command $engineName -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$image = 'docker.io/atmoz/sftp@sha256:c5fb9e4beb8b7054a4c0b65c5e11df47cc20da95ad6002e88aecff62bab06372'
$containerName = 'sftp-conformance-' + [guid]::NewGuid().ToString('N')
$environmentNames = @('SFTP_CONFORMANCE_PORT', 'SFTP_CONFORMANCE_KEY', 'SFTP_CONFORMANCE_USER', 'SFTP_CONFORMANCE_SSH',
    'SFTP_TEST_HOST', 'SFTP_TEST_PORT', 'SFTP_TEST_USER', 'SFTP_TEST_PASSWORD', 'SFTP_TEST_KEYFILE',
    'SFTP_TEST_SSH_PORT', 'SFTP_TEST_ENCRYPTED_KEYFILE', 'SFTP_TEST_KEY_PASSPHRASE')
$savedEnvironment = @{}
foreach ($name in $environmentNames) { $savedEnvironment[$name] = [Environment]::GetEnvironmentVariable($name) }
$created = $false
$keyFixture = $null
Push-Location -LiteralPath $projectRoot
try {
    & (Join-Path $projectRoot 'build.ps1') -Configuration Release -SkipTests
    if ($LASTEXITCODE -ne 0) { throw 'Module build failed.' }
    $keyFixture = & (Join-Path $PSScriptRoot 'Start-TestServer.ps1')
    & (Join-Path $PSScriptRoot 'Start-TestServer.ps1') -Stop -Server $keyFixture
    $password = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(20))
    $containerId = & $engine run --detach --name $containerName --pull missing --publish 127.0.0.1::22 --publish 127.0.0.1::2222 $image "tester:${password}:1000:1000:upload"
    if ($LASTEXITCODE -ne 0) { throw 'OpenSSH reference container failed to start.' }
    $created = $true
    $mapping = & $engine port $containerName 22/tcp
    if ($LASTEXITCODE -ne 0) { throw 'Cannot find the reference SSH port.' }
    $port = [int]($mapping.Trim().Split(':')[-1])
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    while ($true) {
        $probe = [Net.Sockets.TcpClient]::new()
        try {
            $connect = $probe.ConnectAsync('127.0.0.1', $port)
            if ($connect.Wait(1000)) {
                $reader = [IO.StreamReader]::new($probe.GetStream())
                $banner = $reader.ReadLineAsync()
                if ($banner.Wait(1000) -and $banner.Result -and $banner.Result.StartsWith('SSH-2.0-OpenSSH', [StringComparison]::Ordinal)) { break }
            }
        }
        catch [Net.Sockets.SocketException] { }
        catch [AggregateException] { }
        finally { $probe.Dispose() }
        if ([DateTime]::UtcNow -gt $deadline) { throw 'OpenSSH startup timed out.' }
        Start-Sleep -Milliseconds 100
    }
    & $engine exec $containerName mkdir -p /home/tester/.ssh
    if ($LASTEXITCODE -ne 0) { throw 'Cannot create the fixture SSH directory.' }
    $authorizedKeysPath = Join-Path $keyFixture.Root 'authorized_keys'
    [IO.File]::WriteAllLines($authorizedKeysPath, @([IO.File]::ReadAllText($keyFixture.KeyFile + '.pub'), [IO.File]::ReadAllText($keyFixture.EncryptedKeyFile + '.pub')))
    & $engine cp $authorizedKeysPath ($containerName + ':/home/tester/.ssh/authorized_keys')
    if ($LASTEXITCODE -ne 0) { throw 'Cannot install the fixture public key.' }
    & $engine exec $containerName chown -R 1000:1000 /home/tester/.ssh
    if ($LASTEXITCODE -ne 0) { throw 'Cannot set fixture SSH directory ownership.' }
    & $engine exec $containerName chmod 700 /home/tester/.ssh
    if ($LASTEXITCODE -ne 0) { throw 'Cannot set fixture SSH directory permissions.' }
    & $engine exec $containerName chmod 600 /home/tester/.ssh/authorized_keys
    if ($LASTEXITCODE -ne 0) { throw 'Cannot set fixture public-key permissions.' }
    & $engine exec $containerName chown 1000:1000 /home/tester/upload
    if ($LASTEXITCODE -ne 0) { throw 'Cannot align writable fixture directory ownership.' }
    # Keep the jail root protected, while giving the test account a writable SFTP home.
    $configuration = @'
HostKey /etc/ssh/ssh_host_ed25519_key
HostKey /etc/ssh/ssh_host_rsa_key
UseDNS no
PermitRootLogin no
AllowTcpForwarding no
Subsystem sftp internal-sftp
ForceCommand internal-sftp -d /upload
ChrootDirectory %h
'@
    $configurationPath = Join-Path $keyFixture.Root 'sshd_config'
    [IO.File]::WriteAllText($configurationPath, $configuration.Replace("`r`n", "`n") + "`n")
    & $engine cp $configurationPath ($containerName + ':/etc/ssh/sshd_config')
    if ($LASTEXITCODE -ne 0) { throw 'Cannot configure the fixture SFTP home.' }
    & $engine exec $containerName /usr/sbin/sshd -t
    if ($LASTEXITCODE -ne 0) { throw 'Reference sshd configuration is invalid.' }
    & $engine kill --signal HUP $containerName | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot reload the owned reference sshd.' }
    & $engine exec $containerName /usr/sbin/sshd -V
    $env:SFTP_CONFORMANCE_PORT = [string]$port
    $env:SFTP_CONFORMANCE_KEY = $keyFixture.KeyFile
    $env:SFTP_CONFORMANCE_USER = 'tester'
    $env:SFTP_CONFORMANCE_SSH = $sshCommand.Source
    & dotnet test tests/sftp.Tests/sftp.Tests.csproj --configuration Release --nologo --filter 'TestCategory=OpenSshConformance' --logger 'trx;LogFileName=openssh-conformance.trx' --results-directory artifacts/test-results
    if ($LASTEXITCODE -ne 0) { throw 'OpenSSH differential tests failed. See artifacts/test-results/openssh-conformance.trx.' }
    $report = [xml](Get-Content -LiteralPath 'artifacts/test-results/openssh-conformance.trx' -Raw)
    $counters = $report.TestRun.ResultSummary.Counters
    if ([int]$counters.total -eq 0 -or [int]$counters.passed -ne [int]$counters.total) {
        throw 'The OpenSSH comparison did not execute and pass every discovered scenario.'
    }
    if (-not $SkipModuleTests.IsPresent) {
        # A second sshd in the owned container allows exec but has no SFTP subsystem.
        $sshOnlyConfiguration = @'
Port 2222
HostKey /etc/ssh/ssh_host_ed25519_key
HostKey /etc/ssh/ssh_host_rsa_key
UseDNS no
PermitRootLogin no
AllowUsers tester
AllowTcpForwarding no
AuthorizedKeysFile /home/tester/.ssh/authorized_keys
'@
        $sshOnlyPath = Join-Path $keyFixture.Root 'sshd_ssh_only_config'
        [IO.File]::WriteAllText($sshOnlyPath, $sshOnlyConfiguration.Replace("`r`n", "`n") + "`n")
        & $engine cp $sshOnlyPath ($containerName + ':/tmp/sshd_ssh_only_config')
        if ($LASTEXITCODE -ne 0) { throw 'Cannot configure the SSH-only reference endpoint.' }
        & $engine exec $containerName /usr/sbin/sshd -t -f /tmp/sshd_ssh_only_config
        if ($LASTEXITCODE -ne 0) { throw 'SSH-only reference configuration is invalid.' }
        & $engine exec --detach $containerName /usr/sbin/sshd -D -e -f /tmp/sshd_ssh_only_config | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Cannot start the SSH-only reference endpoint.' }
        $sshMapping = & $engine port $containerName 2222/tcp
        if ($LASTEXITCODE -ne 0) { throw 'Cannot find the SSH-only reference port.' }
        $env:SFTP_TEST_SSH_PORT = [string][int]($sshMapping.Trim().Split(':')[-1])
        $env:SFTP_TEST_ENCRYPTED_KEYFILE = $keyFixture.EncryptedKeyFile
        $env:SFTP_TEST_KEY_PASSPHRASE = $keyFixture.KeyPassphrase
        $env:SFTP_TEST_HOST = '127.0.0.1'
        $env:SFTP_TEST_PORT = [string]$port
        $env:SFTP_TEST_USER = 'tester'
        $env:SFTP_TEST_PASSWORD = $password
        $env:SFTP_TEST_KEYFILE = $keyFixture.KeyFile
        Import-Module Pester -RequiredVersion 6.2.0 -ErrorAction Stop
        $config = New-PesterConfiguration
        $config.Run.Path = @('tests/Integration.Tests.ps1', 'tests/Permissions.Tests.ps1', 'tests/Provider.Tests.ps1', 'tests/Transfers.Tests.ps1', 'tests/SshCommand.Tests.ps1')
        $config.Run.Throw = $true
        $config.Run.PassThru = $true
        $config.Filter.ExcludeTag = @('Scp', 'SshExec')
        $config.TestResult.Enabled = $true
        $config.TestResult.OutputPath = 'artifacts/test-results/openssh-module.xml'
        $result = Invoke-Pester -Configuration $config
        if ($result.PassedCount -eq 0) { throw 'No portable module tests ran.' }
    }
}
finally {
    if ($created) {
        & $engine rm --force --volumes $containerName | Out-Null
        if ($LASTEXITCODE -ne 0) { Write-Warning "Could not remove owned container $containerName." }
    }
    foreach ($name in $environmentNames) { [Environment]::SetEnvironmentVariable($name, $savedEnvironment[$name]) }
    Pop-Location
}
