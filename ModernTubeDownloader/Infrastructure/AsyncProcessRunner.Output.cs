using System.Text;

namespace ModernTubeDownloader.Infrastructure;

public sealed partial class AsyncProcessRunner
{
    private sealed record ProcessOutput(IReadOnlyList<string> Lines, long Records, long Oversized, bool Truncated);

    private async Task<ProcessOutput> ReadLinesAsync(StreamReader reader, ProcessOutputMode mode, Action<string>? callback, Action? observedChunk)
    {
        const int streamLineLimit = 64 * 1024;
        const int structuredLimit = 32 * 1024 * 1024;
        var lineLimit = mode == ProcessOutputMode.Structured ? structuredLimit : streamLineLimit;
        var characterLimit = mode switch
        {
            ProcessOutputMode.Structured => structuredLimit,
            ProcessOutputMode.DiagnosticTail => 32 * 1024,
            _ => 4 * 1024 * 1024
        };
        var recordLimit = mode == ProcessOutputMode.DiagnosticTail ? 256 : 16_384;
        var tail = mode == ProcessOutputMode.DiagnosticTail;
        var capture = mode != ProcessOutputMode.Stream;
        var lines = new Queue<string>();
        var buffer = new char[8192];
        var partial = new StringBuilder();
        var retained = 0;
        long observed = 0, oversized = 0;
        bool skipLf = false, discard = false, truncated = false, callbackFailureLogged = false;
        int length;
        while ((length = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) != 0)
        {
            observedChunk?.Invoke();
            for (var start = 0; start < length;)
            {
                if (skipLf)
                {
                    if (buffer[start] == '\n') start++;
                    skipLf = false;
                    if (start == length) break;
                }
                var separator = buffer.AsSpan(start, length - start).IndexOfAny('\r', '\n');
                if (separator < 0)
                {
                    Extend(buffer.AsSpan(start, length - start));
                    break;
                }
                Publish(buffer.AsSpan(start, separator));
                start += separator;
                skipLf = buffer[start++] == '\r';
            }
        }
        if (partial.Length > 0 || discard) Publish([]);
        return new(lines.ToArray(), observed, oversized, truncated);

        void Extend(ReadOnlySpan<char> fragment)
        {
            if (discard) return;
            if (fragment.Length > lineLimit - partial.Length)
            {
                discard = true;
                partial.Clear();
            }
            else partial.Append(fragment);
        }

        void Publish(ReadOnlySpan<char> fragment)
        {
            observed++;
            var size = partial.Length + fragment.Length;
            if (discard || size > lineLimit)
            {
                oversized++;
                truncated = true;
                discard = false;
                partial.Clear();
                return;
            }

            var keep = capture && size <= characterLimit;
            if (tail && keep)
                while (lines.Count == recordLimit || size > characterLimit - retained)
                {
                    retained -= lines.Dequeue().Length;
                    truncated = true;
                }
            else if (keep)
                keep = lines.Count < recordLimit && size <= characterLimit - retained;
            if (capture && !keep) truncated = true;
            if (keep || callback is not null)
            {
                var line = partial.Length == 0 ? fragment.ToString() : partial.Append(fragment).ToString();
                if (keep) { lines.Enqueue(line); retained += size; }
                try { callback?.Invoke(line); }
                catch (Exception error)
                {
                    if (!callbackFailureLogged)
                    {
                        callbackFailureLogged = true;
                        logger.Error("A process output callback failed; output draining will continue.", error);
                    }
                }
            }
            partial.Clear();
        }
    }
}
