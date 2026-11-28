using System.Text;
using McpFileInspector.Model;

namespace McpFileInspector.Services;

/// <summary>Read a bounded literal span without loading earlier lines of a large file into memory.</summary>
internal static class LiteralContentReader
{
    public static async Task<SearchResult> ReadAsync(Stream stream, string path, int first, int? last,
        int maxFileSize, QueryBudget budget, CancellationToken cancellationToken)
    {
        if (first < 1 || last is < 1 || last < first) throw new ArgumentException("Invalid line range.");

        var selected = new StringBuilder();
        var lineNumber = 1;
        var stopped = false;

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true,
            bufferSize: 4096, leaveOpen: true);
        var buffer = new char[4096];

        while (!stopped)
        {
            budget.Check(cancellationToken);

            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0) break;

            for (var index = 0; index < read; index++)
            {
                var character = buffer[index];
                if (character == '\0') throw new UnsupportedContentException();

                if (lineNumber >= first && (!last.HasValue || lineNumber <= last)) selected.Append(character);

                if (selected.Length > maxFileSize) { stopped = true; break; }

                if (character == '\n')
                {
                    lineNumber++;
                    if (last.HasValue && lineNumber > last) { stopped = true; break; }
                }
            }
        }

        var raw = selected.ToString();
        if (raw.Length == 0 && first > 1) throw new ArgumentException("The start line is beyond the available file content.");

        var bounded = budget.TakeContent(raw, maxFileSize);
        var truncated = bounded.Truncated || selected.Length > maxFileSize;
        var content = bounded.Content;
        var end = content.Length == 0 ? first : first + content.Count(c => c == '\n') - (content.EndsWith('\n') ? 1 : 0);

        return new SearchResult
        {
            File = path,
            Content = content,
            ContentHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant(),
            Lines = content.Length == 0 ? null : new LineRange(first, end),
            Truncated = truncated,
            LimitReason = bounded.LimitReason ?? (truncated ? "FILE_SIZE_LIMIT" : null)
        };
    }
}

public sealed class UnsupportedContentException : Exception
{
    public UnsupportedContentException() : base("Binary content or symbolic links cannot be used as source-code evidence.") { }
}
