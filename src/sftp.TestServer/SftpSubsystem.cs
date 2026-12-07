using System.Buffers.Binary;
using System.Globalization;

namespace sftp.TestServer;

/// <summary>SFTP protocol version 3 (draft-ietf-secsh-filexfer-02) over a channel, rooted in one directory.</summary>
internal sealed class SftpSubsystem(Channel channel, ServerOptions options) {
    private const byte Init = 1, Version = 2, Open = 3, Close = 4, Read = 5, Write = 6, LStat = 7, FStat = 8, SetStat = 9, FSetStat = 10,
        OpenDir = 11, ReadDir = 12, Remove = 13, MkDir = 14, RmDir = 15, RealPath = 16, Stat = 17, Rename = 18, ReadLink = 19,
        Extended = 200, ExtendedReply = 201, Status = 101, Handle = 102, Data = 103, Name = 104, Attrs = 105;
    private const uint Ok = 0, Eof = 1, NoSuchFile = 2, PermissionDenied = 3, Failure = 4, BadMessage = 5, OpUnsupported = 8;
    private const uint FlagRead = 1, FlagWrite = 2, FlagAppend = 4, FlagCreate = 8, FlagTruncate = 0x10, FlagExclusive = 0x20;
    private const uint AttrSize = 1, AttrUidGid = 2, AttrPermissions = 4, AttrTimes = 8, AttrExtended = 0x80000000;

    private readonly Dictionary<string, object> _handles = [];
    private int _nextHandle;
    private byte[]? _reply;
    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static bool SamePath(string? left, string right) => string.Equals(left, right, PathComparison);
    private static bool Descendant(string path, string parent) => path.StartsWith(Path.TrimEndingDirectorySeparator(parent) + Path.DirectorySeparatorChar, PathComparison);

    public void Run() {
        byte[] lengthBytes = new byte[4];
        try {
            while (true) {
                int read = channel.Input.Read(lengthBytes.AsSpan(0, 1));
                if (read == 0) {
                    break;
                }

                channel.Input.ReadExactly(lengthBytes.AsSpan(1));
                uint length = BinaryPrimitives.ReadUInt32BigEndian(lengthBytes);
                if (length is < 1 or > 1024 * 1024) {
                    throw new IOException("Invalid SFTP packet length.");
                }
                byte[] packet = new byte[length];
                channel.Input.ReadExactly(packet);
                byte[]? reply;
                lock (options.NamespaceLock) {
                    Dispatch(packet);
                    reply = _reply;
                    _reply = null;
                }
                // Sending may wait for the SSH channel window. Never hold the shared
                // filesystem lock while waiting for a client to consume its response.
                if (reply is not null) { channel.Write(reply); }
            }

        }
        finally {
            lock (options.NamespaceLock) {
                foreach (object handle in _handles.Values) {
                    if (handle is FileHandle file) { options.OpenFiles.TryRemove(file.Stream, out _); file.Stream.Dispose(); }
                }
            }
        }

        channel.Exit(0);
    }

    private void Dispatch(byte[] packet) {
        var reader = new SshReader(packet, 1);
        if (packet[0] == Init) {
            var reply = new SshWriter().Byte(Version).UInt32(3);
            if (options.PosixRename) {
                reply.String("posix-rename@openssh.com").String("1");
            }

            if (options.StatVfs) {
                reply.String("statvfs@openssh.com").String("2");
            }

            Send(reply);

            return;
        }

        uint id = reader.ReadUInt32();
        try {
            switch (packet[0]) {
                case Open:
                    OpenFile(id, reader);
                    break;
                case Close:
                    CloseHandle(id, reader.ReadString());
                    break;
                case Read:
                    ReadFile(id, reader);
                    break;
                case Write:
                    WriteFile(id, reader);
                    break;
                case LStat or Stat:
                    SendAttributes(id, Map(reader.ReadString()));
                    break;
                case FStat:
                    SendHandleAttributes(id, HandleFile(reader.ReadString()));
                    break;
                case SetStat:
                    ApplyAttributes(id, Map(reader.ReadString()), reader);
                    break;
                case FSetStat:
                    FileHandle file = HandleFile(reader.ReadString());
                    ReadAttributes(file.State.Path, reader, file);
                    SendStatus(id, Ok, "");
                    break;
                case OpenDir:
                    OpenDirectory(id, reader.ReadString());
                    break;
                case ReadDir:
                    ReadDirectory(id, reader.ReadString());
                    break;
                case Remove:
                    RemoveFile(id, Map(reader.ReadString()));
                    break;
                case MkDir:
                    MakeDirectory(id, Map(reader.ReadString()), reader);
                    break;
                case RmDir:
                    RemoveDirectory(id, Map(reader.ReadString()));
                    break;
                case RealPath:
                    Canonicalize(id, reader.ReadString());
                    break;
                case Rename:
                    RenameItem(id, reader.ReadString(), reader.ReadString(), overwrite: false);
                    break;
                case ReadLink:
                    SendStatus(id, Exists(Map(reader.ReadString())) ? BadMessage : NoSuchFile, "Not a symbolic link.");
                    break;
                case Extended:
                    ExtendedRequest(id, reader);
                    break;
                default:
                    SendStatus(id, OpUnsupported, "Unsupported request.");
                    break;
            }
        }
        catch (StatusException error) {
            SendStatus(id, error.Code, error.Message);
        }
        catch (FileNotFoundException error) {
            SendStatus(id, NoSuchFile, error.Message);
        }
        catch (DirectoryNotFoundException error) {
            SendStatus(id, NoSuchFile, error.Message);
        }
        catch (UnauthorizedAccessException error) {
            SendStatus(id, PermissionDenied, error.Message);
        }
        catch (IOException error) {
            SendStatus(id, Failure, error.Message);
        }
        catch (NotSupportedException error) {
            SendStatus(id, OpUnsupported, error.Message);
        }
        catch (Exception error) when (error is ArgumentException or OverflowException) {
            SendStatus(id, Failure, error.Message);
        }
    }

    // ---------------------------------------------------------------- paths

    /// <summary>Normalizes a client path to an absolute virtual path; ".." never climbs above the root.</summary>
    private static string Normalize(string path) {
        var parts = new List<string>();
        foreach (string part in path.Split('/', StringSplitOptions.RemoveEmptyEntries)) {
            if (part == ".") {
                continue;
            }

            if (part == "..") {
                if (parts.Count > 0) {
                    parts.RemoveAt(parts.Count - 1);
                }

                continue;
            }

            parts.Add(part);
        }

        return "/" + string.Join('/', parts);
    }

    private string Map(string path) {
        if (path.Length == 0) { throw new FileNotFoundException("No such file."); }
        string local = options.Root;
        foreach (string part in path.Split('/', StringSplitOptions.RemoveEmptyEntries)) {
            // Resolve traversal in order. Lexically removing "missing/.." or a
            // non-searchable directory would bypass POSIX errors and permissions.
            if (!Directory.Exists(local)) { throw new DirectoryNotFoundException("No such directory."); }
            Require(local, 0x40);
            if (part == ".") { continue; }
            if (part == "..") {
                if (local != options.Root) { local = Path.GetDirectoryName(local)!; }
                continue;
            }
            if (part.Contains('\0')) { throw new StatusException(BadMessage); }
            string component = part;
            if (OperatingSystem.IsWindows() && (part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.EndsWith('.') || part.EndsWith(' ') || IsWindowsDeviceName(part) || options.OriginalNames.ContainsKey(Path.Join(local, part)))) {
                component = options.EncodedNames.GetOrAdd((local, part), _ => "sftp-encoded-" + Guid.NewGuid().ToString("N"));
                options.OriginalNames[Path.Join(local, component)] = part;
            }
            local = Path.Join(local, component);
            if ((File.Exists(local) || Directory.Exists(local)) && (File.GetAttributes(local) & FileAttributes.ReparsePoint) != 0) {
                throw new UnauthorizedAccessException("Symbolic links and reparse points are not supported.");
            }
        }
        if (path.EndsWith('/') && File.Exists(local)) { throw new FileNotFoundException("Not a directory."); }
        RequireAncestors(local);
        return local;
    }

    private uint Mode(string local) => options.Permissions.TryGetValue(local, out uint mode) ? mode : Directory.Exists(local) ? 0x1EDu : 0x1A4u;

    private static bool IsWindowsDeviceName(string name) {
        string stem = name.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && stem[3] is >= '1' and <= '9';
    }

    private void Require(string local, uint bits) {
        if ((Mode(local) & bits) != bits) {
            throw new UnauthorizedAccessException("Permission denied.");
        }
    }

    private void RequireAncestors(string local) {
        string? parent = local == options.Root ? null : Path.GetDirectoryName(local);
        while (parent is not null) {
            if (!Directory.Exists(parent)) { throw new DirectoryNotFoundException("No such directory."); }
            Require(parent, 0x40); // Owner execute/search permission.
            if (parent == options.Root) { break; }
            parent = Path.GetDirectoryName(parent);
        }
    }

    private void RequireParentWrite(string local) {
        if (local == options.Root) { throw new UnauthorizedAccessException("Cannot modify the server root."); }
        Require(Path.GetDirectoryName(local)!, 0xC0); // Owner write + search.
    }

    private static bool Exists(string local) => File.Exists(local) || Directory.Exists(local);

    // ---------------------------------------------------------------- requests

    private void OpenFile(uint id, SshReader reader) {
        string local = Map(reader.ReadString());
        uint flags = reader.ReadUInt32();
        bool existed = Exists(local);
        if (existed) {
            if ((flags & FlagRead) != 0 || (flags & FlagWrite) == 0) { Require(local, 0x100); }
            if ((flags & (FlagWrite | FlagTruncate)) != 0) { Require(local, 0x80); }
        }
        else if ((flags & FlagCreate) != 0) { RequireParentWrite(local); }
        if (Directory.Exists(local)) {
            throw new IOException("Is a directory.");
        }

        FileMode mode;
        if ((flags & FlagCreate) != 0) {
            mode = (flags & FlagExclusive) != 0 ? FileMode.CreateNew : (flags & FlagTruncate) != 0 ? FileMode.Create : FileMode.OpenOrCreate;
        }
        else {
            mode = (flags & FlagTruncate) != 0 ? FileMode.Truncate : FileMode.Open;
        }

        FileAccess access = ((flags & FlagRead) != 0, (flags & FlagWrite) != 0) switch {
            (true, true) => FileAccess.ReadWrite,
            (false, true) => FileAccess.Write,
            _ => FileAccess.Read,
        };
        if ((flags & FlagCreate) == 0 && !File.Exists(local)) {
            throw new FileNotFoundException("No such file.");
        }

        // POSIX permits O_TRUNC with O_RDONLY. Truncate through a temporary writable
        // handle, then retain the requested access rights on the returned handle.
        if (access == FileAccess.Read && mode is FileMode.Create or FileMode.Truncate or FileMode.CreateNew) {
            using (var truncate = new FileStream(local, mode, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { }
            mode = FileMode.Open;
        }
        var stream = new FileStream(local, mode, access, FileShare.ReadWrite | FileShare.Delete);
        if (existed && (flags & FlagTruncate) != 0) { ClearPrivileges(local); }
        if ((flags & FlagAppend) != 0) {
            stream.Seek(0, SeekOrigin.End);
        }

        try {
            uint creationMode = ReadCreationMode(reader, 0x1B6);
            if (!existed) { options.Permissions[local] = creationMode; }
            var state = options.OpenFiles.Values.FirstOrDefault(state => SamePath(state.Path, local)) ?? new OpenFileState(local, Mode(local));
            options.OpenFiles[stream] = state;
            SendHandle(id, new FileHandle(stream, (flags & FlagAppend) != 0, state));
        }
        catch { stream.Dispose(); throw; }
    }

    private void ReadFile(uint id, SshReader reader) {
        FileHandle handle = HandleFile(reader.ReadString());
        FileStream stream = handle.Stream;
        ulong offset = reader.ReadUInt64();
        if (offset > long.MaxValue) { throw new StatusException(BadMessage); }
        int length = (int)Math.Min(reader.ReadUInt32(), 256 * 1024 - 1024);
        if (length == 0) { Send(new SshWriter().Byte(Data).UInt32(id).Binary([])); return; }
        if (!stream.CanRead) { throw new StatusException(NoSuchFile); } // OpenSSH maps EBADF to NO_SUCH_FILE.
        stream.Position = (long)offset;
        byte[] buffer = new byte[length];
        int read = stream.Read(buffer);
        if (read == 0) {
            SendStatus(id, Eof, "End of file.");

            return;
        }

        Send(new SshWriter().Byte(Data).UInt32(id).Binary(buffer.AsSpan(0, read)));
    }

    private void WriteFile(uint id, SshReader reader) {
        FileHandle handle = HandleFile(reader.ReadString());
        FileStream stream = handle.Stream;
        if (!stream.CanWrite) { throw new StatusException(NoSuchFile); }
        ulong offset = reader.ReadUInt64();
        if (!handle.Append && offset > long.MaxValue) { throw new StatusException(BadMessage); }
        byte[] data = reader.ReadBinary();
        // Append applies to every WRITE, regardless of the supplied offset.
        lock (options.Permissions) {
            stream.Position = handle.Append ? stream.Length : checked((long)offset);
            stream.Write(data);
            stream.Flush();
            if (data.Length > 0) { ClearPrivileges(handle.State.Path, handle.State); }
        }
        SendStatus(id, Ok, "");
    }

    private void CloseHandle(uint id, string handle) {
        if (!_handles.Remove(handle, out object? value)) {
            SendStatus(id, NoSuchFile, "Invalid handle.");

            return;
        }

        if (value is FileHandle file) { options.OpenFiles.TryRemove(file.Stream, out _); file.Stream.Dispose(); }
        SendStatus(id, Ok, "");
    }

    private void OpenDirectory(uint id, string path) {
        string local = Map(path);
        if (!Directory.Exists(local)) {
            throw new DirectoryNotFoundException("No such directory.");
        }

        Require(local, 0x100); // POSIX opendir needs read; search is needed for entry attributes.

        var entries = new Queue<string>([".", "..", .. Directory.EnumerateFileSystemEntries(local).Select(Path.GetFileName).OfType<string>()]);
        string handle = (_nextHandle++).ToString(CultureInfo.InvariantCulture);
        _handles[handle] = new DirectoryListing(local, entries);
        Send(new SshWriter().Byte(Handle).UInt32(id).String(handle));
    }

    private void ReadDirectory(uint id, string handle) {
        if (!_handles.TryGetValue(handle, out object? value) || value is not DirectoryListing listing) {
            SendStatus(id, Failure, "Invalid handle.");

            return;
        }

        if (listing.Entries.Count == 0) {
            SendStatus(id, Eof, "End of directory.");

            return;
        }
        if ((Mode(listing.Path) & 0x40) == 0) {
            listing.Entries.Clear();
            SendStatus(id, Eof, "End of directory.");
            return;
        }

        var batch = new List<string>();
        while (listing.Entries.Count > 0 && batch.Count < 100) {
            batch.Add(listing.Entries.Dequeue());
        }

        var writer = new SshWriter().Byte(Name).UInt32(id).UInt32((uint)batch.Count);
        foreach (string name in batch) {
            string local = name switch {
                "." => listing.Path,
                ".." => listing.Path == options.Root ? options.Root : Path.GetDirectoryName(listing.Path) ?? listing.Path,
                _ => Path.Join(listing.Path, name),
            };
            string virtualName = options.OriginalNames.GetValueOrDefault(local, name);
            writer.String(virtualName).String(virtualName);
            WriteAttributes(writer, local);
        }

        Send(writer);
    }

    private void RemoveFile(uint id, string local) {
        RequireParentWrite(local);
        if (Directory.Exists(local)) { throw new IOException("Is a directory."); }
        if (!File.Exists(local)) {
            throw new FileNotFoundException("No such file.");
        }

        File.Delete(local);
        foreach (OpenFileState state in options.OpenFiles.Values.Where(state => SamePath(state.Path, local))) { state.Path = null; }
        options.Permissions.TryRemove(local, out _);
        SendStatus(id, Ok, "");
    }

    private void MakeDirectory(uint id, string local, SshReader reader) {
        RequireParentWrite(local);
        if (Exists(local)) {
            throw new IOException("Already exists.");
        }

        if (!Directory.Exists(Path.GetDirectoryName(local))) {
            throw new DirectoryNotFoundException("No such directory.");
        }

        Directory.CreateDirectory(local);
        options.Permissions[local] = (ReadCreationMode(reader, 0x1FF) & 0x3FF) | (Mode(Path.GetDirectoryName(local)!) & 0x400);
        SendStatus(id, Ok, "");
    }

    private void RemoveDirectory(uint id, string local) {
        RequireParentWrite(local);
        if (File.Exists(local)) { throw new DirectoryNotFoundException("Not a directory."); }
        if (!Directory.Exists(local)) {
            throw new DirectoryNotFoundException("No such directory.");
        }

        if (Directory.EnumerateFileSystemEntries(local).Any()) {
            throw new IOException("Directory not empty.");
        }

        Directory.Delete(local);
        options.Permissions.TryRemove(local, out _);
        SendStatus(id, Ok, "");
    }

    private void Canonicalize(uint id, string path) {
        string normalized = Normalize(path);
        // OpenSSH canonicalizes a missing final component, but not a missing parent.
        string local = Map(path.Length == 0 ? "/" : path);
        if (!Exists(local) && !Directory.Exists(Path.GetDirectoryName(local))) { throw new DirectoryNotFoundException("No such directory."); }

        var writer = new SshWriter().Byte(Name).UInt32(id).UInt32(1).String(normalized).String(normalized);
        WriteAttributes(writer, null);
        Send(writer);
    }

    private void RenameItem(uint id, string from, string to, bool overwrite) {
        string source = Map(from);
        string target = Map(to);
        RequireParentWrite(source);
        RequireParentWrite(target);
        if (!Exists(source)) {
            throw new FileNotFoundException("No such file.");
        }
        if (SamePath(source, target) && overwrite) { SendStatus(id, Ok, ""); return; }

        // Version 3 RENAME fails when the target exists; posix-rename replaces it.
        if (Exists(target) && !overwrite) {
            throw new IOException("Target exists.");
        }
        // OpenSSH maps rename(2)'s EINVAL for a descendant destination to BAD_MESSAGE.
        if (Directory.Exists(source) && Descendant(target, source)) { throw new StatusException(BadMessage); }

        if (Directory.Exists(source)) {
            if (overwrite && File.Exists(target)) { throw new StatusException(NoSuchFile); }
            if (overwrite && Directory.Exists(target)) { Directory.Delete(target); }
            Directory.Move(source, target);
        }
        else {
            if (Directory.Exists(target)) { throw new StatusException(Failure); }
            if (overwrite && OperatingSystem.IsWindows() && File.Exists(target)) {
                // ReplaceFile preserves an open destination inode; MoveFileEx rejects it.
                File.Replace(source, target, null);
            }
            else { File.Move(source, target, overwrite); }
        }
        foreach (OpenFileState state in options.OpenFiles.Values.Distinct()) {
            string? path = state.Path;
            if (path is not null && (SamePath(path, source) || Descendant(path, source))) { state.Path = target + path[source.Length..]; }
            else if (SamePath(path, target)) { state.Path = null; } // An overwritten inode remains alive through existing handles.
        }
        // Encoded Windows backing names belong to their virtual parent. Move the
        // lookup keys along with a renamed directory so its children keep their names.
        foreach (var pair in options.EncodedNames.ToArray()) {
            if (SamePath(pair.Key.Parent, source) || Descendant(pair.Key.Parent, source)) {
                options.EncodedNames.TryRemove(pair.Key, out _);
                options.EncodedNames[(target + pair.Key.Parent[source.Length..], pair.Key.Name)] = pair.Value;
            }
        }
        foreach (var pair in options.OriginalNames.ToArray()) {
            if (Descendant(pair.Key, source)) {
                options.OriginalNames.TryRemove(pair.Key, out _);
                options.OriginalNames[target + pair.Key[source.Length..]] = pair.Value;
            }
        }
        options.OriginalNames.TryRemove(source, out _);

        var storedPermissions = options.Permissions.ToArray();
        foreach (var pair in storedPermissions) {
            if (SamePath(pair.Key, target) || Descendant(pair.Key, target)) {
                options.Permissions.TryRemove(pair.Key, out _);
            }
        }
        foreach (var pair in storedPermissions) {
            if (SamePath(pair.Key, source) || Descendant(pair.Key, source)) {
                options.Permissions.TryRemove(pair.Key, out _);
                options.Permissions[target + pair.Key[source.Length..]] = pair.Value;
            }
        }
        SendStatus(id, Ok, "");
    }

    private void ExtendedRequest(uint id, SshReader reader) {
        string name = reader.ReadString();
        if (name == "posix-rename@openssh.com" && options.PosixRename) {
            RenameItem(id, reader.ReadString(), reader.ReadString(), overwrite: true);

            return;
        }

        if (name == "statvfs@openssh.com" && options.StatVfs) {
            string local = Map(reader.ReadString());
            if (!Exists(local)) {
                throw new FileNotFoundException("No such file.");
            }

            // Fixed numbers so tests can check the arithmetic: 4096-byte blocks, 1000 total, 250 free, 200 available.
            Send(new SshWriter().Byte(ExtendedReply).UInt32(id)
                .UInt64(4096).UInt64(4096).UInt64(1000).UInt64(250).UInt64(200)
                .UInt64(100).UInt64(50).UInt64(40).UInt64(1).UInt64(0).UInt64(255));

            return;
        }

        SendStatus(id, OpUnsupported, "Unsupported extension.");
    }

    // ---------------------------------------------------------------- attributes

    private void SendAttributes(uint id, string local) {
        if (!Exists(local)) {
            throw new FileNotFoundException("No such file.");
        }

        var writer = new SshWriter().Byte(Attrs).UInt32(id);
        WriteAttributes(writer, local);
        Send(writer);
    }

    private void WriteAttributes(SshWriter writer, string? local) {
        if (local is null) {
            writer.UInt32(0);

            return;
        }
        if ((File.GetAttributes(local) & FileAttributes.ReparsePoint) != 0) { throw new UnauthorizedAccessException("Symbolic links and reparse points are not supported."); }

        bool directory = Directory.Exists(local);
        long size = directory ? 0 : new FileInfo(local).Length;
        DateTime modified = directory ? Directory.GetLastWriteTimeUtc(local) : File.GetLastWriteTimeUtc(local);
        uint time = (uint)new DateTimeOffset(modified, TimeSpan.Zero).ToUnixTimeSeconds();
        // The host file system may not keep Unix permissions, so the server remembers what clients set.
        uint mode = Mode(local);
        uint permissions = (directory ? 0x4000u : 0x8000u) | mode;
        writer.UInt32(AttrSize | AttrUidGid | AttrPermissions | AttrTimes)
            .UInt64((ulong)size)
            .UInt32(1000)
            .UInt32(1000)
            .UInt32(permissions)
            .UInt32((uint)new DateTimeOffset(File.GetLastAccessTimeUtc(local), TimeSpan.Zero).ToUnixTimeSeconds())
            .UInt32(time);
    }

    private void ApplyAttributes(uint id, string local, SshReader reader) {
        if (!Exists(local)) {
            throw new FileNotFoundException("No such file.");
        }

        ReadAttributes(local, reader);
        SendStatus(id, Ok, "");
    }

    private void SendHandleAttributes(uint id, FileHandle file) {
        var writer = new SshWriter().Byte(Attrs).UInt32(id);
        writer.UInt32(AttrSize | AttrUidGid | AttrPermissions | AttrTimes)
            .UInt64((ulong)file.Stream.Length).UInt32(1000).UInt32(1000).UInt32(0x8000 | file.State.Mode)
            .UInt32((uint)new DateTimeOffset(File.GetLastAccessTimeUtc(file.Stream.SafeFileHandle), TimeSpan.Zero).ToUnixTimeSeconds())
            .UInt32((uint)new DateTimeOffset(File.GetLastWriteTimeUtc(file.Stream.SafeFileHandle), TimeSpan.Zero).ToUnixTimeSeconds());
        Send(writer);
    }

    private void ClearPrivileges(string? local, OpenFileState? handleState = null) {
        uint mode = handleState?.Mode ?? Mode(local!);
        mode &= ~0x800u; // Writing as an unprivileged user clears setuid.
        if ((mode & 0x8) != 0) { mode &= ~0x400u; } // Linux clears executable setgid too.
        if (local is not null) {
            options.Permissions[local] = mode;
            foreach (OpenFileState state in options.OpenFiles.Values.Where(state => SamePath(state.Path, local))) { state.Mode = mode; }
        }
        if (handleState is not null) { handleState.Mode = mode; }
    }

    private static uint ReadCreationMode(SshReader reader, uint defaultMode) {
        uint flags = reader.ReadUInt32();
        if ((flags & AttrSize) != 0) { reader.ReadUInt64(); }
        if ((flags & AttrUidGid) != 0) { reader.ReadUInt32(); reader.ReadUInt32(); }
        uint mode = (flags & AttrPermissions) != 0 ? reader.ReadUInt32() & 0xFFF : defaultMode;
        if ((flags & AttrTimes) != 0) { reader.ReadUInt32(); reader.ReadUInt32(); }
        return mode & ~0x12u; // OpenSSH's default 0022 umask applies only at creation.
    }

    private void ReadAttributes(string? local, SshReader reader, FileHandle? handle = null) {
        uint flags = reader.ReadUInt32();
        if ((flags & AttrSize) != 0) {
            ulong size = reader.ReadUInt64();
            if (handle is not null) {
                if (!handle.Stream.CanWrite) { throw new StatusException(BadMessage); }
                handle.Stream.SetLength(checked((long)size));
                ClearPrivileges(local, handle.State);
            }
            else if (local is not null && File.Exists(local)) {
                Require(local, 0x80);
                using var stream = new FileStream(local, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                stream.SetLength((long)size);
                ClearPrivileges(local);
            }
            else { throw new StatusException(Failure); }
        }

        if ((flags & AttrUidGid) != 0) {
            uint owner = reader.ReadUInt32();
            uint group = reader.ReadUInt32();
            if (owner is not (1000 or uint.MaxValue) || group is not (1000 or uint.MaxValue)) { throw new StatusException(PermissionDenied); }
        }

        if ((flags & AttrPermissions) != 0) {
            uint mode = reader.ReadUInt32() & 0xFFF;
            if (local is not null) { options.Permissions[local] = mode; }
            foreach (OpenFileState state in options.OpenFiles.Values.Where(state => local is not null && SamePath(state.Path, local))) { state.Mode = mode; }
            if (handle is not null) { handle.State.Mode = mode; }
        }

        if ((flags & AttrTimes) != 0) {
            DateTime accessed = DateTimeOffset.FromUnixTimeSeconds(reader.ReadUInt32()).UtcDateTime;
            DateTime modified = DateTimeOffset.FromUnixTimeSeconds(reader.ReadUInt32()).UtcDateTime;
            if (handle is not null) {
                File.SetLastWriteTimeUtc(handle.Stream.SafeFileHandle, modified);
                File.SetLastAccessTimeUtc(handle.Stream.SafeFileHandle, accessed);
            }
            else if (Directory.Exists(local)) {
                Directory.SetLastWriteTimeUtc(local, modified);
                Directory.SetLastAccessTimeUtc(local, accessed);
            }
            else {
                File.SetLastWriteTimeUtc(local!, modified);
                File.SetLastAccessTimeUtc(local!, accessed);
            }
        }

        if ((flags & AttrExtended) != 0) {
            uint count = reader.ReadUInt32();
            for (uint i = 0; i < count; i++) { reader.ReadString(); reader.ReadBinary(); }
        }
    }

    // ---------------------------------------------------------------- replies

    private FileHandle HandleFile(string handle) =>
        _handles.TryGetValue(handle, out object? value) && value is FileHandle file ? file : throw new IOException("Invalid handle.");

    private void SendHandle(uint id, object value) {
        string handle = (_nextHandle++).ToString(CultureInfo.InvariantCulture);
        _handles[handle] = value;
        Send(new SshWriter().Byte(Handle).UInt32(id).String(handle));
    }

    private void SendStatus(uint id, uint code, string message) =>
        Send(new SshWriter().Byte(Status).UInt32(id).UInt32(code).String(message).String(""));

    private void Send(SshWriter writer) {
        byte[] body = writer.ToArray();
        byte[] packet = new byte[4 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(packet, (uint)body.Length);
        body.CopyTo(packet, 4);
        _reply = packet;
    }

    private sealed record DirectoryListing(string Path, Queue<string> Entries);
    private sealed record FileHandle(FileStream Stream, bool Append, OpenFileState State);
    private sealed class StatusException(uint code) : Exception("SFTP status " + code.ToString(CultureInfo.InvariantCulture)) {
        public uint Code { get; } = code;
    }
}
