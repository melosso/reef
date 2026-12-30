using System.Text;
using System.Text.RegularExpressions;
using Reef.Core.Workflows.Exceptions;

namespace Reef.Core.Ssh;

public static partial class ShellText
{
    // Values become shell variables, so a value cannot add a command. Plain values stay in the text for devices without a POSIX shell
    public static string Bind(string command, Regex blocks, Func<string, string> evaluate)
    {
        var variables = new StringBuilder();
        var text = new StringBuilder();
        var (end, count, quote) = (0, 0, '\0');
        foreach (Match block in blocks.Matches(command))
        {
            var before = command[end..block.Index];
            quote = QuoteAfter(before, quote);
            text.Append(before);
            end = block.Index + block.Length;
            var value = evaluate(block.Groups[1].Value);
            if (Plain().IsMatch(value))
            {
                text.Append(value);
                continue;
            }
            var name = $"${{reef_{++count}}}";
            variables.Append($"reef_{count}={Quote(value)}\n");
            text.Append(quote switch { '"' => name, '\'' => $"'\"{name}\"'", _ => $"\"{name}\"" });
        }
        return $"{variables}{text}{command[end..]}";
    }

    public static string Quote(string value) => $"'{value.Replace("'", "'\\''")}'";

    // The shell expands ~ only outside quotes
    public static string Path(string path) => Home(path) is { } rest ? rest.Length == 0 ? "~" : $"~/{Quote(rest)}" : Quote(path);

    // SFTP resolves a relative path from the home directory
    public static string Remote(string path) => Home(path) is { } rest ? rest.Length == 0 ? "." : rest : path;

    private static string? Home(string path) => path switch
    {
        "~" => "",
        ['~', '/', .. var rest] => rest.TrimStart('/'),
        ['~', ..] => throw new NodeExecutionException($"'{path}' is not a valid path. Use ~/ for the home directory"),
        _ => null
    };

    private static char QuoteAfter(string text, char quote)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && quote != '\'')
                i++;
            else if (quote == '\0' && text[i] is ('"' or '\''))
                quote = text[i];
            else if (text[i] == quote)
                quote = '\0';
        }
        return quote;
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_./:@%+,][A-Za-z0-9_./:@%+,-]*\z")]
    private static partial Regex Plain();
}
