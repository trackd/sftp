# Development

[Documentation](../README.md) · [README](../../README.md)

## Build and test

Run from the repository root with PowerShell 7.6+ and the .NET 10 SDK:

```powershell
./build.ps1
```

The build bootstraps its pinned PowerShell tooling, builds the module into `output`, generates command help, and runs validation, PowerShell and .NET tests, and formatting checks. The integration tests use the shared local test server; generating its keys does not require `ssh-keygen`.

See [testing scripts and OpenSSH interoperability](testing.md) for the fixture's supported behavior, optional independent-client tests, and the container-based OpenSSH comparison. The OpenSSH comparison runs separately from the default build.

## Documentation layout

Keep the [README](../../README.md) focused on installation, a quick start, and a few representative capabilities. Put workflows in these guides and parameter details in the [command reference](../README.md#command-reference).

`docs/en-US` contains authored command help used by the build to generate `Get-Help` output. Guides live outside that directory so they are not imported as command help.

## Bundled dependencies

The module ships SSH.NET and its required libraries: `Renci.SshNet`, `BouncyCastle.Cryptography`, `Microsoft.Extensions.Logging.Abstractions`, and `Microsoft.Extensions.DependencyInjection.Abstractions`.

The dependency-free server implementation lives in `src/sftp.TestServer`; the standalone `tests/sftp.TestServer` host and the module's test-server commands use the same library. Consumers of the built module do not need the .NET SDK, containers, or external key tools to start a local fixture.
