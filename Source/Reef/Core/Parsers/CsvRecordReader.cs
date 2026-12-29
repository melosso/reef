using System.Text;

namespace Reef.Core.Parsers;

// Reads one record at a time, because a quoted field can hold line breaks
public sealed class CsvRecordReader(TextReader reader, char delimiter, char quote, bool trim, int line)
{
    private int _line = line;
    private bool _skipLineFeed;

    // The line where the last record starts
    public int LineNumber { get; private set; }

    // The file ended inside quotes
    public bool IsOpen { get; private set; }

    // Null at the end of the file, empty lines are skipped
    public List<string>? Read()
    {
        while (true)
        {
            LineNumber = _line + 1;
            var (fields, ended) = ReadLine();
            if (IsOpen || fields.Count > 0)
                return fields;
            if (ended)
                return null;
        }
    }

    private (List<string> Fields, bool Ended) ReadLine()
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var (quoted, inQuotes, quoteSeen) = (false, false, false);
        while (reader.Read() is var next and >= 0)
        {
            var c = (char)next;
            var followsReturn = _skipLineFeed;
            _skipLineFeed = false;
            if (c == '\n' && followsReturn && !inQuotes)
                continue;
            if (inQuotes)
            {
                if (quoteSeen && c != quote)
                    (inQuotes, quoteSeen) = (false, false);
                else if (c == quote && !quoteSeen)
                {
                    quoteSeen = true;
                    continue;
                }
                else
                {
                    quoteSeen = false;
                    if (c == '\n')
                        _line++;
                    current.Append(c);
                    continue;
                }
            }
            if (c is '\r' or '\n')
            {
                _line++;
                _skipLineFeed = c == '\r';
                return (End(), false);
            }
            if (c == delimiter)
                Add();
            else if (c == quote && (current.Length == 0 || trim && string.IsNullOrWhiteSpace(current.ToString())))
            {
                current.Clear();
                quoted = inQuotes = true;
            }
            else
                current.Append(c);
        }
        IsOpen = inQuotes && !quoteSeen;
        return (End(), true);

        List<string> End()
        {
            if (fields.Count > 0 || quoted || current.Length > 0 && !(trim && string.IsNullOrWhiteSpace(current.ToString())))
                Add();
            return fields;
        }

        void Add()
        {
            fields.Add(trim ? current.ToString().Trim() : current.ToString());
            current.Clear();
        }
    }
}
