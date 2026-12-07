using System.Text.Json;
using sftp.TestServer;

internal static class Program {
    /// <summary>
    /// sftp.TestServer --root DIR --user NAME [--password PW] [--authorized-key FILE.pub] [--port N] [--no-posix-rename] [--no-statvfs]
    /// Prints one JSON line with the port and host key fingerprint, then serves until stdin closes.
    /// </summary>
    private static int Main(string[] args) {
        var arguments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++) {
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) {
                arguments[args[i]] = args[++i];
            }
            else {
                flags.Add(args[i]);
            }
        }

        if (!arguments.TryGetValue("--root", out string? root) || !arguments.TryGetValue("--user", out string? user)) {
            Console.Error.WriteLine("Usage: sftp.TestServer --root DIR --user NAME [--password PW] [--authorized-key FILE.pub] [--port N] [--no-posix-rename] [--no-statvfs]");

            return 2;
        }

        Directory.CreateDirectory(root);
        var keys = new List<string>();
        if (arguments.TryGetValue("--authorized-key", out string? authorized)) {
            keys.AddRange(File.ReadAllLines(authorized));
        }
        if (arguments.TryGetValue("--client-key-directory", out string? keyDirectory)) {
            foreach (string name in new[] { "id_ecdsa", "id_ecdsa_encrypted" }) {
                var key = LocalSftpServer.CreateClientKey(name.EndsWith("encrypted", StringComparison.Ordinal) ? arguments["--key-passphrase"] : null);
                File.WriteAllText(Path.Join(keyDirectory, name), key.PrivateKey);
                RestrictPrivateKey(Path.Join(keyDirectory, name));
                File.WriteAllText(Path.Join(keyDirectory, name + ".pub"), key.PublicKey);
                keys.Add(key.PublicKey);
            }
        }
        using var server = LocalSftpServer.Start(root, user, arguments.GetValueOrDefault("--password"),
            int.Parse(arguments.GetValueOrDefault("--port", "0"), System.Globalization.CultureInfo.InvariantCulture),
            keys,
            !flags.Contains("--no-posix-rename"), !flags.Contains("--no-statvfs"), !flags.Contains("--no-sftp"));
        Console.WriteLine(JsonSerializer.Serialize(new { port = server.Port, fingerprint = server.HostKeyFingerprint }));
        Console.Out.Flush();
        Console.In.ReadToEnd();
        return 0;
    }

    private static void RestrictPrivateKey(string path) {
        if (OperatingSystem.IsWindows()) {
            var security = new System.Security.AccessControl.FileSecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            var owner = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
            security.SetOwner(owner);
            security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(owner,
                System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
            System.IO.FileSystemAclExtensions.SetAccessControl(new FileInfo(path), security);
        }
        else {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
}
