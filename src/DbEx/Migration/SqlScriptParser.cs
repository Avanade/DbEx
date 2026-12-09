namespace DbEx.Migration;

/// <summary>
/// Provides SQL script parsing capabilities; specifically, <c>GO</c> batch splitting and tokenization.
/// </summary>
/// <remarks>The <see cref="SplitIntoBatches"/> and <see cref="Tokenize"/> behaviors are intentionally compatible with the <see href="https://github.com/DbUp/DbUp">DbUp</see> <c>SqlCommandSplitter</c> and
/// <c>SqlCommandReader</c> (that were previously used) to ensure existing scripts continue to execute exactly as before. Recognized constructs are <c>'quoted'</c> strings, <c>[bracketed]</c> text (with <c>]]</c> escaping),
/// <c>--</c> comments, and nested <c>/* */</c> comments. A carriage return not followed by a line feed is discarded.</remarks>
internal static class SqlScriptParser
{
    private const string Delimiter = "GO";
    private static readonly char[] _tokenDelimiters = ['(', ')', ';', ',', '='];

    /// <summary>
    /// Splits the <paramref name="sql"/> into its executable batches using the <c>GO</c> delimiter.
    /// </summary>
    /// <param name="sql">The SQL script.</param>
    /// <returns>The trimmed non-empty batches (comments are retained).</returns>
    /// <remarks>A <c>GO</c> (case-insensitive) is only a delimiter where preceded by whitespace (or start of script), and followed by whitespace, a <c>;</c> (which is consumed), or end of script; it is not recognized within a string,
    /// bracketed text, or comment. A repeat count (e.g. <c>GO 5</c>) is not supported.</remarks>
    public static List<string> SplitIntoBatches(string sql)
    {
        var batches = new List<string>();
        var sb = new StringBuilder();

        Scan(sql, (type, c) =>
        {
            if (type != SqlCharacterType.Delimiter)
                sb.Append(c);
        }, () =>
        {
            var batch = sb.ToString().Trim();
            if (batch.Length > 0)
            {
                batches.Add(batch);
                sb.Clear();
            }
        });

        return batches;
    }

    /// <summary>
    /// Tokenizes the <paramref name="sql"/> into whitespace-separated words, excluding comments and <c>GO</c> delimiters.
    /// </summary>
    /// <param name="sql">The SQL script.</param>
    /// <returns>The tokens.</returns>
    /// <remarks>Quoted strings and bracketed text are retained as-is (including within a word). A <c>(</c>, <c>)</c>, <c>;</c>, <c>,</c> or <c>=</c> starts a new token and is retained as the first character of that token.</remarks>
    public static string[] Tokenize(string sql)
    {
        var words = new List<string>();
        var sb = new StringBuilder();

        Scan(sql, (type, c) =>
        {
            switch (type)
            {
                case SqlCharacterType.Command:
                    if (char.IsWhiteSpace(c) || _tokenDelimiters.Contains(c))
                    {
                        if (sb.Length > 0)
                            words.Add(sb.ToString());

                        sb.Clear();
                        if (char.IsWhiteSpace(c))
                            break;
                    }

                    sb.Append(c);
                    break;

                case SqlCharacterType.BracketedText:
                case SqlCharacterType.QuotedString:
                    sb.Append(c);
                    break;
            }
        }, null);

        if (sb.Length > 0)
            words.Add(sb.ToString());

        return [.. words];
    }

    /// <summary>
    /// Scans the <paramref name="sql"/> character-by-character, classifying each, and signaling the end of each batch.
    /// </summary>
    /// <param name="sql">The SQL script.</param>
    /// <param name="onCharacter">The action invoked for each character read.</param>
    /// <param name="onBatchEnded">The action invoked at the end of each batch (and at the end of the script).</param>
    private static void Scan(string sql, Action<SqlCharacterType, char> onCharacter, Action? onBatchEnded)
    {
        sql.ThrowIfNull(nameof(sql));
        int i = -1;

        // Advances to the next character, skipping a carriage return that is not followed by a line feed.
        bool Next()
        {
            while (++i < sql.Length)
            {
                if (sql[i] != '\r' || (i + 1 < sql.Length && sql[i + 1] == '\n'))
                    return true;
            }

            return false;
        }

        char Peek(int offset = 1) => i + offset < sql.Length ? sql[i + offset] : '\0';
        bool IsSlashStarStart() => sql[i] == '/' && Peek() == '*';

        // Reads a (nested) slash-star comment; the current character is the opening slash.
        void ReadSlashStarComment()
        {
            onCharacter(SqlCharacterType.SlashStarComment, sql[i]);
            Next();
            onCharacter(SqlCharacterType.SlashStarComment, sql[i]);

            while (Next())
            {
                if (sql[i] == '*' && Peek() == '/')
                {
                    onCharacter(SqlCharacterType.SlashStarComment, sql[i]);
                    Next();
                    onCharacter(SqlCharacterType.SlashStarComment, sql[i]);
                    return;
                }

                if (IsSlashStarStart())
                {
                    ReadSlashStarComment();
                    continue;
                }

                onCharacter(SqlCharacterType.SlashStarComment, sql[i]);
            }
        }

        while (Next())
        {
            var c = sql[i];
            if (c == '\'')
            {
                onCharacter(SqlCharacterType.QuotedString, c);
                while (Next())
                {
                    onCharacter(SqlCharacterType.QuotedString, sql[i]);
                    if (sql[i] == '\'')
                        break;
                }
            }
            else if (c == '[')
            {
                onCharacter(SqlCharacterType.BracketedText, c);
                while (Next())
                {
                    onCharacter(SqlCharacterType.BracketedText, sql[i]);
                    if (sql[i] == ']')
                    {
                        if (Peek() != ']')
                            break;

                        Next();
                        onCharacter(SqlCharacterType.BracketedText, sql[i]);
                    }
                }
            }
            else if (c == '-' && Peek() == '-')
            {
                onCharacter(SqlCharacterType.DashComment, c);
                while (Next())
                {
                    onCharacter(SqlCharacterType.DashComment, sql[i]);
                    if (sql[i] == '\n')
                        break;
                }
            }
            else if (IsSlashStarStart())
                ReadSlashStarComment();
            else if (IsDelimiterStart())
            {
                // The delimiter is only valid where followed by whitespace, a terminating semicolon, or the end of the script.
                var start = i;
                i += Delimiter.Length - 1;
                var after = Peek();
                if (after == ';' || after == '\0')
                {
                    if (i + 1 < sql.Length)
                        i++;

                    for (int j = start; j <= i; j++)
                    {
                        onCharacter(SqlCharacterType.Delimiter, sql[j]);
                    }

                    onBatchEnded?.Invoke();
                }
                else if (char.IsWhiteSpace(after))
                {
                    for (int j = start; j <= i; j++)
                    {
                        onCharacter(SqlCharacterType.Delimiter, sql[j]);
                    }

                    onBatchEnded?.Invoke();
                }
                else
                {
                    for (int j = start; j <= i; j++)
                    {
                        onCharacter(SqlCharacterType.Command, sql[j]);
                    }
                }
            }
            else
                onCharacter(SqlCharacterType.Command, c);
        }

        onBatchEnded?.Invoke();

        // Determines whether the current character is the start of the delimiter; must be preceded by whitespace or the start of the script.
        bool IsDelimiterStart()
        {
            var last = i == 0 ? '\0' : sql[i - 1];
            return (last == '\0' || char.IsWhiteSpace(last))
                && i + Delimiter.Length - 1 < sql.Length
                && string.Compare(sql, i, Delimiter, 0, Delimiter.Length, StringComparison.OrdinalIgnoreCase) == 0;
        }
    }

    /// <summary>
    /// Defines the <see cref="Scan"/> character types.
    /// </summary>
    private enum SqlCharacterType
    {
        /// <summary>Command text.</summary>
        Command,

        /// <summary>A <c>/* */</c> comment.</summary>
        SlashStarComment,

        /// <summary>A <c>--</c> comment.</summary>
        DashComment,

        /// <summary>A <c>[bracketed]</c> text.</summary>
        BracketedText,

        /// <summary>A <c>'quoted'</c> string.</summary>
        QuotedString,

        /// <summary>A <c>GO</c> delimiter.</summary>
        Delimiter
    }
}
