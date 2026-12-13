using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Java.Lang;
using Process = Java.Lang.Process;

namespace ModernTubeDownloader.Android.Runtime.Poc;

internal sealed record WorkerRequest(string Operation, string? Url = null, string? Fixture = null,
    IReadOnlyList<string>? Options = null);

internal sealed class WorkerProcess(RuntimePackage runtime)
{
    private static readonly UTF8Encoding utf8 = new(false, true);

    internal Task RunAsync(WorkerRequest request, string directory, Action<JsonElement> receive, CancellationToken token) =>
        Task.Run(() => RunCoreAsync(request, directory, receive, token), token);

    private async Task RunCoreAsync(WorkerRequest request, string directory, Action<JsonElement> receive,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        Directory.CreateDirectory(directory);
        using var work = new Java.IO.File(directory);
        using var builder = new ProcessBuilder(Path.Combine(runtime.NativeDirectory, "libmtdworker.so"),
            runtime.Payload, runtime.NativeDirectory, directory);
        builder.Directory(work);
        var environment = builder.Environment()!;
        environment["LD_LIBRARY_PATH"] = runtime.NativeDirectory;
        environment["TMPDIR"] = directory;
        environment["HOME"] = directory;
        using var process = builder.Start()!;
        var workerPid = 0;
        using var cancellation = deadline.Token.Register(() =>
        {
            var group = Volatile.Read(ref workerPid);
            if (process.IsAlive && group != 0)
                Kill(-group, 9);
            else if (process.IsAlive)
                process.DestroyForcibly();
        });
        using var source = new StreamReader(process.InputStream!, utf8);
        using var errors = process.ErrorStream!;
        var drain = errors.CopyToAsync(Stream.Null);
        try
        {
            var handshake = await source.ReadLineAsync(deadline.Token).ConfigureAwait(false)
                ?? throw new InvalidDataException("WORKER_HANDSHAKE_MISSING");
            using var hello = JsonDocument.Parse(handshake);
            var pid = hello.RootElement.GetProperty("pid").GetInt32();
            if (pid <= 1 || hello.RootElement.GetProperty("event").GetString() != "worker" || GetProcessGroup(pid) != pid)
                throw new InvalidDataException("WORKER_IDENTITY_MISMATCH");
            Volatile.Write(ref workerPid, pid);
            deadline.Token.ThrowIfCancellationRequested();
            await using (var input = new StreamWriter(process.OutputStream!, utf8))
                await input.WriteLineAsync(JsonSerializer.Serialize(request with { Options = request.Options ?? [] },
                    RuntimePackage.Json)).ConfigureAwait(false);

            var completed = false;
            string? failure = null;
            while (await source.ReadLineAsync(deadline.Token).ConfigureAwait(false) is { } line)
            {
                if (line.Length > 2 * 1024 * 1024)
                    throw new InvalidDataException("WORKER_FRAME_LIMIT");
                using var frame = JsonDocument.Parse(line);
                var payload = frame.RootElement;
                var kind = payload.GetProperty("event").GetString();
                if (kind == "failed")
                {
                    failure = "WORKER_" + SafeCode(payload.GetProperty("code").GetString());
                    continue;
                }
                completed |= kind == "completed";
                receive(payload);
            }
            var exitCode = await process.WaitForAsync().WaitAsync(deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            if (failure is not null)
                throw new InvalidOperationException(failure);
            if (!completed || exitCode != 0)
                throw new InvalidOperationException($"WORKER_EXIT_{exitCode}");
        }
        catch (System.Exception error) when (deadline.IsCancellationRequested && IsInterruptedRead(error))
        {
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("WORKER_TIMEOUT");
        }
        finally
        {
            if (process.IsAlive)
            {
                var group = Volatile.Read(ref workerPid);
                if (group != 0) Kill(-group, 9);
                process.DestroyForcibly();
            }
            await process.WaitForAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            try { await drain.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
            // Stderr is discarded. Android may close this Java stream when the child exits.
            catch (System.Exception error) when (IsInterruptedRead(error)) { }
        }
    }

    private static bool IsInterruptedRead(System.Exception error) =>
        error is OperationCanceledException or IOException or Java.IO.IOException or ObjectDisposedException;

    internal static string SafeCode(string? value) =>
        value is { Length: > 0 and <= 72 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? value : "INVALID_CODE";

    [DllImport("libc.so", EntryPoint = "kill")]
    private static extern int Kill(int processGroup, int signal);

    [DllImport("libc.so", EntryPoint = "getpgid")]
    private static extern int GetProcessGroup(int pid);
}
