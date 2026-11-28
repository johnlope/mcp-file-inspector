using System.Text.RegularExpressions;
using McpFileInspector.Model;

namespace McpFileInspector.Services;

public partial class FileService
{
    private static FileSymbol? ParseCSharpSymbol(string line, int lineNumber)
    {
        if (line.StartsWith("//") || line.StartsWith("/*") || line.StartsWith("*")) return null;

        var match = Regex.Match(line, @"\b(class|interface|struct|enum|record)\s+([A-Za-z0-9_]+)", RegexOptions.NonBacktracking);
        if (match.Success)
        {
            return new FileSymbol(match.Groups[1].Value, match.Groups[2].Value, lineNumber, line);
        }

        // Métodos o funciones C# (visibilidad + tipo retorno + nombre + paréntesis)
        var methodMatch = Regex.Match(line, @"\b(public|private|protected|internal|static|async|override|virtual)\s+[\w\<\>\[\]\?,\s]+\s+([A-Za-z0-9_]+)\s*\(", RegexOptions.NonBacktracking);
        if (methodMatch.Success && !line.Contains("=") && !line.Contains(" new "))
        {
            return new FileSymbol("method", methodMatch.Groups[2].Value, lineNumber, line);
        }

        return null;
    }

    private static FileSymbol? ParseSqlSymbol(string line, int lineNumber)
    {
        if (line.StartsWith("--") || line.StartsWith("/*")) return null;

        var match = Regex.Match(line, @"\b(CREATE|ALTER)\s+(PROCEDURE|PROC|FUNCTION|VIEW|TABLE)\s+([\[\]\w\.]+)", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
        if (match.Success)
        {
            return new FileSymbol(match.Groups[2].Value.ToUpperInvariant(), match.Groups[3].Value.Replace("[", "").Replace("]", ""), lineNumber, line);
        }

        return null;
    }

    private static FileSymbol? ParseJsTsSymbol(string line, int lineNumber)
    {
        if (line.StartsWith("//") || line.StartsWith("/*") || line.StartsWith("*")) return null;

        var classMatch = Regex.Match(line, @"\bclass\s+([A-Za-z0-9_]+)", RegexOptions.NonBacktracking);
        if (classMatch.Success)
        {
            return new FileSymbol("class", classMatch.Groups[1].Value, lineNumber, line);
        }

        var funcMatch = Regex.Match(line, @"\bfunction\s+([A-Za-z0-9_]+)\s*\(", RegexOptions.NonBacktracking);
        if (funcMatch.Success)
        {
            return new FileSymbol("function", funcMatch.Groups[1].Value, lineNumber, line);
        }

        var arrowOrMethod = Regex.Match(line, @"\b(const|let|var)\s+([A-Za-z0-9_]+)\s*=\s*(?:async\s*)?\([^)]*\)\s*=>", RegexOptions.NonBacktracking);
        if (arrowOrMethod.Success)
        {
            return new FileSymbol("function", arrowOrMethod.Groups[2].Value, lineNumber, line);
        }

        return null;
    }

}

