using System.Collections.Concurrent;
using System.Text;
using Renci.SshNet;

namespace sftp;

internal static class SshCommandStreaming {
    internal static void Execute(SshCommand command, Encoding encoding, string sessionName,
        Action<SshCommandOutput> publish, Action flushVerbose, CancellationToken cancellationToken) {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var output = new BlockingCollection<SshCommandOutput>(64);
        Task execution = command.ExecuteAsync(stop.Token);
        Task stdout = Task.Run(() => Pump(command.OutputStream, SshOutputKind.StandardOutput), CancellationToken.None);
        Task stderr = Task.Run(() => Pump(command.ExtendedOutputStream, SshOutputKind.StandardError), CancellationToken.None);
        try {
            while (true) {
                cancellationToken.ThrowIfCancellationRequested();
                if (output.TryTake(out SshCommandOutput? chunk, 25, cancellationToken)) {
                    publish(chunk); // Only the pipeline thread calls PowerShell APIs.
                }
                flushVerbose();
                if (execution.IsFaulted || execution.IsCanceled) { execution.GetAwaiter().GetResult(); }
                if (stdout.IsFaulted) { stdout.GetAwaiter().GetResult(); }
                if (stderr.IsFaulted) { stderr.GetAwaiter().GetResult(); }
                if (execution.IsCompleted && stdout.IsCompleted && stderr.IsCompleted && output.Count == 0) { break; }
            }
            execution.GetAwaiter().GetResult();
            stdout.GetAwaiter().GetResult();
            stderr.GetAwaiter().GetResult();
        }
        finally {
            stop.Cancel();
            // A stopped consumer or failed command can leave readers blocked on a pipe.
            // Dispose the command before joining them, and observe all task exceptions.
            if (!stdout.IsCompleted || !stderr.IsCompleted || !execution.IsCompletedSuccessfully) { command.Dispose(); }
            try { Task.WhenAll(execution, stdout, stderr).GetAwaiter().GetResult(); }
            catch (Exception error) when (error is OperationCanceledException or IOException or ObjectDisposedException or Renci.SshNet.Common.SshException or InvalidOperationException) {
                // The original failure/cancellation is reported by the pipeline thread.
            }
        }

        void Pump(Stream source, SshOutputKind stream) {
            using var reader = new StreamReader(new ReadBatchStream(source), encoding, detectEncodingFromByteOrderMarks: true, bufferSize: 8192);
            char[] buffer = new char[8192];
            int count;
            while ((count = reader.Read(buffer, 0, buffer.Length)) != 0) {
                output.Add(new SshCommandOutput(command.CommandText, stream, new string(buffer, 0, count)) { SessionName = sessionName }, stop.Token);
            }
        }
    }

    // StreamReader.Read may fill a character buffer across several pipe reads. Return
    // a short byte read so it publishes available text without waiting for more output.
    // StreamReader still owns BOM detection and incremental multibyte decoding.
    private sealed class ReadBatchStream(Stream source) : Stream {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => source.Read(buffer, offset, count > 1 ? count - 1 : count);
        public override int Read(Span<byte> buffer) => source.Read(buffer.Length > 1 ? buffer[..^1] : buffer);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
