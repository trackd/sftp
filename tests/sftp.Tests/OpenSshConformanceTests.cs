using System.Globalization;
using sftp.TestServer;

namespace sftp.Tests;

[TestClass]
[TestCategory("OpenSshConformance")]
public sealed class OpenSshConformanceTests {
    private static readonly SemaphoreSlim s_slots = new(3); // Keep concurrent handshakes below OpenSSH MaxStartups.
    public static IEnumerable<object[]> Scenarios() {
        foreach (bool exists in new[] { false, true }) {
            for (uint flags = 0; flags < 64; flags++) {
                yield return new object[] { "open-" + (exists ? "existing-" : "missing-") + flags.ToString(CultureInfo.InvariantCulture) };
            }
        }
        foreach (string scenario in new[] {
            "read-boundaries", "write-hole", "invalid-handles", "attributes", "handle-after-rename", "handle-after-remove", "readonly-handle-size",
            "ownership-change", "mkdir-modes", "file-creation-modes", "remove-types", "rename-existing", "posix-rename-files", "posix-rename-directories",
            "rename-same-path", "list-directory", "list-without-search", "permission-file", "permission-parent", "path-normalization", "trailing-slash", "realpath-missing",
            "backslash-name", "unknown-extension", "readlink-regular-file", "setstat-directory-size", "zero-read", "directory-handle-attributes",
            "path-names", "creation-ignores-other-attributes", "large-read", "append-multiple-writes", "fsetstat-after-chmod", "rename-encoded-directory",
            "read-cap", "invalid-offset", "zero-read-writeonly-handle", "overwritten-open-handle", "special-bits-after-write", "setgid-directory-inheritance",
            "missing-dotdot", "denied-dotdot", "rename-types", "empty-paths", "rename-descendant",
        }) { yield return new object[] { scenario }; }
    }

    [TestMethod]
    [DynamicData(nameof(Scenarios))]
    public void MatchesOpenSsh(string scenario) {
        string? referencePort = Environment.GetEnvironmentVariable("SFTP_CONFORMANCE_PORT");
        if (referencePort is null) { Assert.Inconclusive("Run tests/Invoke-OpenSshConformance.ps1 to provision the OpenSSH oracle."); }
        string key = Environment.GetEnvironmentVariable("SFTP_CONFORMANCE_KEY") ?? throw new AssertFailedException("Missing conformance key.");
        string user = Environment.GetEnvironmentVariable("SFTP_CONFORMANCE_USER") ?? "tester";
        string work = Path.Join(Path.GetTempPath(), "sftp-conformance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Join(work, "root", "upload"));
        string remote = "/upload/probe-" + Guid.NewGuid().ToString("N");
        s_slots.Wait();
        try {
            using var server = LocalSftpServer.Start(Path.Join(work, "root"), user, null, authorizedKeys: File.ReadLines(key + ".pub"));
            using var reference = new OpenSshWireClient(int.Parse(referencePort, CultureInfo.InvariantCulture), user, key, Path.Join(work, "known_hosts"), remote);
            using var actual = new OpenSshWireClient(server.Port, user, key, Path.Join(work, "known_hosts"), remote);
            foreach (var client in new[] { reference, actual }) {
                client.Mkdir("");
                client.Transcript.Clear();
                Exercise(client, scenario);
            }
            CollectionAssert.AreEqual(reference.Transcript, actual.Transcript,
                scenario + "\nOpenSSH:\n" + string.Join('\n', reference.Transcript) + "\nEmbedded:\n" + string.Join('\n', actual.Transcript));
        }
        finally {
            try { Directory.Delete(work, recursive: true); }
            finally { s_slots.Release(); }
        }
    }

    private static void Exercise(OpenSshWireClient c, string scenario) {
        if (scenario.StartsWith("open-", StringComparison.Ordinal)) {
            bool exists = scenario.StartsWith("open-existing-", StringComparison.Ordinal);
            if (exists) { c.Seed("file"); }
            uint flags = uint.Parse(scenario[(scenario.LastIndexOf('-') + 1)..], CultureInfo.InvariantCulture);
            c.Open("opened", "file", flags);
            c.ReadFile("read", "opened", 0, 100);
            c.Write("write", "opened", 1, "X");
            c.Close("opened");
            c.Stat("result", "file");
            return;
        }
        switch (scenario) {
            case "rename-descendant":
                c.Mkdir("source");
                c.Mkdir("source/child");
                c.Seed("source/keep");
                c.Rename("source", "source/child", true);
                c.Rename("source", "source/missing", true);
                c.Rename("source", "source/child");
                c.Rename("source", "source/missing");
                c.Stat("child-preserved", "source/child");
                c.Stat("file-preserved", "source/keep");
                break;
            case "missing-dotdot":
                c.Seed("file");
                c.Stat("through-missing", "missing/../file");
                c.Request("canonical-through-missing", 16, w => w.String(c.Path("missing/../file")));
                break;
            case "denied-dotdot":
                c.Seed("file");
                c.Mkdir("denied");
                c.Chmod("denied", 0);
                c.Stat("through-denied", "denied/../file");
                c.Chmod("denied", 0x1C0);
                break;
            case "rename-types":
                c.Seed("file");
                c.Mkdir("dir");
                c.Rename("file", "dir", true);
                c.Rename("dir", "file", true);
                c.Stat("file", "file");
                c.Stat("dir", "dir");
                break;
            case "empty-paths":
                c.Request("stat-empty", 17, w => w.String(""));
                c.Request("open-empty", 3, w => w.String("").UInt32(1).UInt32(0));
                c.Request("opendir-empty", 11, w => w.String(""));
                break;
            case "path-names":
                foreach (string name in new[] { "colon:name", "CON", "trailing.", "trailing ", "%name", "question?", "[brackets]" }) {
                    c.Seed(name);
                    c.Stat("name", name);
                }
                c.Request("opendir", 11, w => w.String(c.Path("")), "dir");
                c.Request("listing", 12, w => w.String(c.Handle("dir")));
                c.Close("dir");
                break;
            case "creation-ignores-other-attributes":
                c.Request("create", 3, w => w.String(c.Path("file")).UInt32(26).UInt32(15).UInt64(123).UInt32(2000).UInt32(2000).UInt32(0x180).UInt32(1).UInt32(1), "h");
                c.Stat("created", "file");
                c.Close("h");
                break;
            case "large-read":
            case "read-cap":
                uint length = scenario == "large-read" ? 100000u : 300000u;
                c.Seed("file", new string('x', (int)length));
                c.Open("h", "file", 1);
                c.ReadFile("large", "h", 0, length);
                c.Close("h");
                break;
            case "invalid-offset":
                c.Seed("file");
                c.Open("h", "file", 3);
                c.ReadFile("negative-read", "h", ulong.MaxValue, 1);
                c.Write("negative-write", "h", ulong.MaxValue, "X");
                c.Close("h");
                break;
            case "zero-read-writeonly-handle":
                c.Open("h", "file", 26);
                c.ReadFile("zero", "h", 0, 0);
                c.Close("h");
                break;
            case "overwritten-open-handle":
                c.Seed("source", "source");
                c.Seed("target", "target");
                c.Open("old", "target", 3);
                c.Rename("source", "target", true);
                c.ReadFile("old-contents", "old", 0, 100);
                c.Request("old-fstat", 8, w => w.String(c.Handle("old")));
                c.Close("old");
                c.Open("new", "target", 1);
                c.ReadFile("new-contents", "new", 0, 100);
                c.Close("new");
                break;
            case "special-bits-after-write":
                c.Seed("file");
                c.Chmod("file", 0xDED);
                c.Open("h", "file", 2);
                c.Write("write", "h", 0, "X");
                c.Close("h");
                c.Stat("mode", "file");
                break;
            case "setgid-directory-inheritance":
                c.Mkdir("parent");
                c.Chmod("parent", 0x5ED);
                c.Mkdir("parent/child");
                c.Stat("inherited", "parent/child");
                break;
            case "append-multiple-writes":
                c.Seed("file", "start");
                c.Open("h", "file", 6);
                c.Write("append1", "h", 0, "-one");
                c.Write("append2", "h", 999, "-two");
                c.Close("h");
                c.Open("r", "file", 1);
                c.ReadFile("contents", "r", 0, 100);
                c.Close("r");
                break;
            case "fsetstat-after-chmod":
                c.Seed("file");
                c.Open("h", "file", 3);
                c.Chmod("file", 0);
                c.Request("resize-open-handle", 10, w => w.String(c.Handle("h")).UInt32(1).UInt64(2));
                c.Request("fstat", 8, w => w.String(c.Handle("h")));
                c.Close("h");
                break;
            case "rename-encoded-directory":
                c.Mkdir("back\\slash");
                c.Seed("back\\slash/child:name");
                c.Rename("back\\slash", "moved");
                c.Stat("child", "moved/child:name");
                break;
            case "read-boundaries":
                c.Seed("file", "abcdef");
                c.Open("h", "file", 1);
                c.ReadFile("partial", "h", 2, 2);
                c.ReadFile("tail", "h", 5, 100);
                c.ReadFile("eof", "h", 6, 1);
                c.ReadFile("beyond", "h", 100, 1);
                c.Close("h");
                break;
            case "zero-read":
                c.Seed("file");
                c.Open("h", "file", 1);
                c.ReadFile("zero", "h", 0, 0);
                c.Close("h");
                break;
            case "write-hole":
                c.Open("h", "file", 26);
                c.Write("hole", "h", 8, "X");
                c.Close("h");
                c.Open("r", "file", 1);
                c.ReadFile("content", "r", 0, 20);
                c.Close("r");
                break;
            case "invalid-handles":
                c.ReadFile("invalid-read", "missing", 0, 1);
                c.Write("invalid-write", "missing", 0, "x");
                c.Close("missing");
                c.Request("invalid-fstat", 8, w => w.String(c.Handle("missing")));
                break;
            case "attributes":
                c.Seed("file");
                c.Request("attributes", 9, w => w.String(c.Path("file")).UInt32(13).UInt64(4).UInt32(0x180).UInt32(1577934245).UInt32(1612325106));
                c.Stat("stat", "file", times: true);
                c.Stat("lstat", "file", type: 7, times: true);
                c.Open("h", "file", 3);
                c.Request("fstat", 8, w => w.String(c.Handle("h")), times: true);
                c.Close("h");
                break;
            case "handle-after-rename":
            case "handle-after-remove":
                c.Seed("file");
                c.Open("h", "file", 3);
                if (scenario == "handle-after-rename") { c.Rename("file", "moved"); }
                else { c.Remove("file"); }
                c.Request("fstat", 8, w => w.String(c.Handle("h")));
                c.Request("fsetstat", 10, w => w.String(c.Handle("h")).UInt32(1).UInt64(3));
                c.Request("fsetstat-metadata", 10, w => w.String(c.Handle("h")).UInt32(12).UInt32(0x180).UInt32(1577934245).UInt32(1612325106));
                c.Request("fstat-metadata", 8, w => w.String(c.Handle("h")), times: true);
                c.ReadFile("content", "h", 0, 100);
                c.Close("h");
                break;
            case "readonly-handle-size":
                c.Seed("file");
                c.Open("h", "file", 1);
                c.Request("fsetstat", 10, w => w.String(c.Handle("h")).UInt32(1).UInt64(2));
                c.Stat("size", "file");
                c.Close("h");
                break;
            case "ownership-change":
                c.Seed("file");
                c.Request("chown", 9, w => w.String(c.Path("file")).UInt32(2).UInt32(2000).UInt32(2000));
                c.Stat("unchanged", "file");
                break;
            case "mkdir-modes":
            case "file-creation-modes":
                foreach (uint mode in new uint[] { 0, 0x180, 0x1C0, 0x1B6, 0x1FF, 0x9ED, 0x3FF }) {
                    string path = "mode-" + mode.ToString(CultureInfo.InvariantCulture);
                    if (scenario == "mkdir-modes") { c.Mkdir(path, mode); }
                    else { c.Open("h", path, 26, mode); c.Close("h"); }
                    c.Stat("mode", path);
                }
                break;
            case "remove-types":
                c.Seed("file");
                c.Mkdir("dir");
                c.Remove("dir");
                c.Remove("file", directory: true);
                c.Remove("missing");
                c.Remove("missing", directory: true);
                c.Seed("dir/child");
                c.Remove("dir", directory: true);
                break;
            case "rename-existing":
            case "posix-rename-files":
                c.Seed("source", "source");
                c.Seed("target", "target");
                c.Chmod("source", 0x180);
                c.Chmod("target", 0x100);
                c.Rename("source", "target", scenario == "posix-rename-files");
                c.Stat("source", "source");
                c.Stat("target", "target");
                break;
            case "posix-rename-directories":
                c.Mkdir("source", 0x1C0);
                c.Mkdir("target");
                c.Seed("source/file");
                c.Rename("source", "target", true);
                c.Stat("moved", "target/file");
                c.Stat("directory", "target");
                break;
            case "rename-same-path":
                c.Seed("file");
                c.Mkdir("dir");
                c.Rename("file", "file");
                c.Rename("file", "file", true);
                c.Rename("dir", "dir", true);
                break;
            case "list-directory":
            case "list-without-search":
                c.Mkdir("dir");
                c.Seed("dir/a");
                c.Seed("dir/b");
                if (scenario == "list-without-search") { c.Chmod("dir", 0x100); }
                c.Request("opendir", 11, w => w.String(c.Path("dir")), "dir");
                c.Request("readdir", 12, w => w.String(c.Handle("dir")));
                c.Request("eof", 12, w => w.String(c.Handle("dir")));
                c.Close("dir");
                break;
            case "directory-handle-attributes":
                c.Mkdir("dir");
                c.Request("opendir", 11, w => w.String(c.Path("dir")), "dir");
                c.Request("fstat-directory", 8, w => w.String(c.Handle("dir")));
                c.Close("dir");
                break;
            case "permission-file":
                c.Seed("file");
                c.Chmod("file", 0);
                c.Open("read", "file", 1);
                c.Open("write", "file", 2);
                c.Stat("stat", "file");
                c.Chmod("file", 0x180);
                c.Open("restored", "file", 3);
                c.Close("restored");
                break;
            case "permission-parent":
                c.Mkdir("dir");
                c.Seed("dir/file");
                c.Chmod("dir", 0x140);
                c.Open("create-denied", "dir/new", 26);
                c.Remove("dir/file");
                c.Chmod("dir", 0x100);
                c.Stat("search-denied", "dir/file");
                c.Chmod("dir", 0x1C0);
                break;
            case "path-normalization":
                c.Mkdir("dir");
                c.Seed("file");
                c.Stat("dot", "./file");
                c.Stat("dotdot", "dir/../file");
                c.Stat("double-slash", "dir//../file");
                c.Request("canonical", 16, w => w.String(c.Path("dir/../file")));
                break;
            case "trailing-slash":
                c.Seed("file");
                c.Stat("trailing-file", "file/");
                c.Open("trailing-open", "file/", 1);
                c.Mkdir("dir");
                c.Stat("trailing-dir", "dir/");
                break;
            case "realpath-missing":
                c.Request("realpath-missing", 16, w => w.String(c.Path("missing")));
                c.Stat("missing-parent", "missing/file");
                c.Mkdir("missing/child");
                break;
            case "backslash-name":
                c.Seed("back\\slash");
                c.Stat("backslash", "back\\slash");
                c.Stat("slash", "back/slash");
                break;
            case "unknown-extension":
                c.Request("unknown-extension", 200, w => w.String("unknown@example.invalid"));
                break;
            case "readlink-regular-file":
                c.Seed("file");
                c.Request("readlink", 19, w => w.String(c.Path("file")));
                c.Request("missing-readlink", 19, w => w.String(c.Path("missing")));
                break;
            case "setstat-directory-size":
                c.Mkdir("dir");
                c.Request("directory-size", 9, w => w.String(c.Path("dir")).UInt32(1).UInt64(3));
                break;
            default:
                throw new AssertFailedException("Unknown scenario " + scenario);
        }
    }
}
