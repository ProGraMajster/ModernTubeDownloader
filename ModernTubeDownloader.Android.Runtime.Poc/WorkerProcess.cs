using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Java.Lang;

namespace ModernTubeDownloader.Android.Runtime.Poc;

internal sealed record WorkerRequest(string Operation, string? Url = null, string? Fixture = null,
    IReadOnlyList<string>? Options = null);

internal sealed class WorkerProcess(RuntimePackage runtime)
{
    private static readonly UTF8Encoding utf8 = new(false, true);

    internal Task RunAsync(WorkerRequest request, string directory, Action<JsonElement> receive, CancellationToken token,
        TimeSpan? timeout = null)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Linux delivers the parent-death signal when the launching thread retires.
        // Hold that thread until the worker has been reaped, including during cancellation.
        var launcher = new System.Threading.Thread(() =>
        {
            try
            {
                RunCoreAsync(request, directory, receive, token, timeout ?? TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
                completion.TrySetResult();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { completion.TrySetCanceled(token); }
            catch (System.Exception error) { completion.TrySetException(error); }
        }) { IsBackground = true, Name = "MTD native worker owner" };
        launcher.Start();
        return completion.Task;
    }

    private async Task RunCoreAsync(WorkerRequest request, string directory, Action<JsonElement> receive,
        CancellationToken token, TimeSpan timeout)
    {
        token.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        Directory.CreateDirectory(directory);
        using var work = new Java.IO.File(directory);
        using var builder = new ProcessBuilder(Path.Combine(runtime.NativeDirectory, "libmtdworker.so"),
            runtime.Payload, runtime.NativeDirectory, directory);
        builder.Directory(work);
        var environment = builder.Environment()!;
        environment["LD_LIBRARY_PATH"] = runtime.NativeDirectory;
        environment["TMPDIR"] = directory;
        environment["HOME"] = directory;
        var operationId = Guid.NewGuid().ToString("N");
        var ownerPid = global::Android.OS.Process.MyPid();
        var launcherTid = global::Android.OS.Process.MyTid();
        environment["MTD_POC_OPERATION_ID"] = operationId;
        environment["MTD_POC_OWNER_PID"] = ownerPid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        environment["MTD_POC_LAUNCHER_TID"] = launcherTid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var receiptPath = Path.Combine(directory, ".worker-parent-death");
        using var process = builder.Start()!;
        var workerPid = 0;
        int? exit = null;
        var stopGate = new object();
        string? stopReason = null;
        void Terminate(string reason)
        {
            lock (stopGate)
            {
                if (stopReason is not null || !process.IsAlive) return;
                stopReason = reason;
                var group = Volatile.Read(ref workerPid);
                var groupVerified = group > 1 && GetProcessGroup(group) == group;
                var groupSignaled = groupVerified && Kill(-group, 9) == 0;
                if (!groupSignaled) process.DestroyForcibly();
                receive(JsonSerializer.SerializeToElement(new
                {
                    @event = "worker-signal", operationId, ownerPid, launcherTid, pid = group > 1 ? group : (int?)null,
                    pgid = groupVerified ? group : (int?)null, reason, signal = 9, groupSignaled
                }));
            }
        }
        using var cancellation = deadline.Token.Register(() => Terminate(token.IsCancellationRequested ? "cancel" : "timeout"));
        using var source = new StreamReader(process.InputStream!, utf8);
        using var errors = process.ErrorStream!;
        var drain = errors.CopyToAsync(Stream.Null);
        try
        {
            var handshake = await source.ReadLineAsync(deadline.Token).ConfigureAwait(false)
                ?? throw new InvalidDataException("WORKER_HANDSHAKE_MISSING");
            using var hello = JsonDocument.Parse(handshake);
            var pid = hello.RootElement.GetProperty("pid").GetInt32();
            if (pid <= 1 || hello.RootElement.GetProperty("event").GetString() != "worker" ||
                hello.RootElement.GetProperty("ppid").GetInt32() != ownerPid ||
                hello.RootElement.GetProperty("launcherTid").GetInt32() != launcherTid ||
                hello.RootElement.GetProperty("operationId").GetString() != operationId ||
                hello.RootElement.GetProperty("pgid").GetInt32() != pid || GetProcessGroup(pid) != pid)
                throw new InvalidDataException("WORKER_IDENTITY_MISMATCH");
            Volatile.Write(ref workerPid, pid);
            receive(hello.RootElement.Clone());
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
            exit = exitCode;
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
            Terminate("cleanup");
            exit ??= await process.WaitForAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            var receipt = File.Exists(receiptPath) ? File.ReadAllBytes(receiptPath) : [];
            receive(JsonSerializer.SerializeToElement(new
            {
                @event = "worker-exit", operationId, ownerPid, launcherTid, pid = workerPid > 1 ? workerPid : (int?)null,
                pgid = workerPid > 1 ? workerPid : (int?)null,
                status = exit, managedStop = stopReason, parentDeathSignal = receipt.Length == 8 ? BitConverter.ToInt32(receipt) : (int?)null,
                parentDeathSender = receipt.Length == 8 ? BitConverter.ToInt32(receipt, 4) : (int?)null
            }));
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
