using McpFileInspector.Abstractions;
using McpFileInspector.Configurations;
using McpFileInspector.Model;

namespace McpFileInspector.Services;

public sealed class QueryLimitException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class QueryBudget(CodeContextOptions options, TimeProvider clock, ReviewSession session)
{
    private readonly object gate = new();
    private readonly List<CodeQueryRecord> queries = [];
    private long? startedAt;
    private int calls;
    private long bytes;

    public void Begin(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (gate)
        {
            startedAt ??= clock.GetTimestamp();
            CheckTime();

            if (calls >= options.MaxCalls) throw new QueryLimitException("CALL_LIMIT", "The review session call limit was reached.");
            if (bytes >= options.MaxBytes) throw new QueryLimitException("BYTE_LIMIT", "The review session byte limit was reached.");

            calls++;
        }
    }

    public void Check(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) CheckTime();
    }

    public bool TryConsume(long count)
    {
        lock (gate)
        {
            CheckTime();

            if (count > options.MaxBytes - bytes) return false;

            bytes += count;
            return true;
        }
    }

    public (string Content, bool Truncated, string? LimitReason) TakeContent(string text, int fileLimit)
    {
        lock (gate)
        {
            CheckTime();

            var remaining = Math.Min(fileLimit, options.MaxBytes - bytes);
            var used = 0;
            var characters = 0;

            foreach (var rune in text.EnumerateRunes())
            {
                if (used + rune.Utf8SequenceLength > remaining) break;

                used += rune.Utf8SequenceLength;
                characters += rune.Utf16SequenceLength;
            }

            bytes += used;
            var truncated = characters != text.Length;

            return (text[..characters], truncated, truncated ? (remaining < fileLimit ? "BYTE_LIMIT" : "FILE_SIZE_LIMIT") : null);
        }
    }

    public CancellationTokenSource CreateDeadline(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            CheckTime();

            var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var elapsed = startedAt.HasValue ? clock.GetElapsedTime(startedAt.Value) : TimeSpan.Zero;
            deadline.CancelAfter(TimeSpan.FromSeconds(options.MaxSeconds) - elapsed);

            return deadline;
        }
    }

    public void Record(string type, string path, int? first = null, int? last = null)
    {
        lock (gate) queries.Add(new(type, path, first, last));
    }

    public SessionSummary Summary()
    {
        lock (gate)
            return new(calls, bytes, startedAt.HasValue ? clock.GetElapsedTime(startedAt.Value).TotalSeconds : 0, queries.ToArray())
            { ReviewRequestId = session.ReviewRequestId };
    }

    private void CheckTime()
    {
        if (startedAt.HasValue && clock.GetElapsedTime(startedAt.Value).TotalSeconds >= options.MaxSeconds)
            throw new QueryLimitException("TIME_LIMIT", "The review session time limit was reached.");
    }
}
