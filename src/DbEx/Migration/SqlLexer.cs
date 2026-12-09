namespace DbEx.Migration;

/// <summary>
/// Provides the base SQL lexer for structural analysis (e.g. statement counting); not intended for execution.
/// </summary>
/// <remarks>The generic lexing loop is provided here; database-specific behavior (comments, quoting, escapes and special literals) is provided by a provider-specific implementation overriding the protected members.
/// <para>Comments are removed, and string literals, quoted identifiers and special literals are replaced with a placeholder token.</para></remarks>
public abstract class SqlLexer
{
    /// <summary>
    /// Defines the <see cref="TryReadSpecialLiteral"/> result.
    /// </summary>
    protected enum SpecialLiteralResult
    {
        /// <summary>No special literal starts at the index.</summary>
        None,

        /// <summary>The special literal was read.</summary>
        Read,

        /// <summary>The special literal is unterminated; therefore, the content can not be reliably lexed.</summary>
        Unterminated
    }

    /// <summary>
    /// Lexes the <paramref name="sql"/> into words and punctuation.
    /// </summary>
    /// <param name="sql">The SQL content.</param>
    /// <returns>The tokens; or <c>null</c> where the content could not be reliably lexed (e.g. unterminated literal or comment).</returns>
    public List<string>? Lex(string sql)
    {
        sql.ThrowIfNull(nameof(sql));
        var tokens = new List<string>();
        var word = new StringBuilder();
        int i = 0;

        void Flush()
        {
            if (word.Length > 0)
                tokens.Add(word.ToString());

            word.Clear();
        }

        while (i < sql.Length)
        {
            var c = sql[i];
            var next = i + 1 < sql.Length ? sql[i + 1] : '\0';

            if (IsLineCommentStart(sql, i))
            {
                Flush();
                while (i < sql.Length && sql[i] != '\n' && sql[i] != '\r')
                    i++;

                continue;
            }

            if (c == '/' && next == '*')
            {
                if (!CanLexBlockComment(sql, i))
                    return null;

                Flush();
                if (!SupportsNestedBlockComments)
                {
                    var close = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (close < 0)
                        return null;

                    i = close + 2;
                    continue;
                }

                var depth = 0;
                while (i < sql.Length)
                {
                    if (sql[i] == '/' && i + 1 < sql.Length && sql[i + 1] == '*') { depth++; i += 2; }
                    else if (sql[i] == '*' && i + 1 < sql.Length && sql[i + 1] == '/') { i += 2; if (--depth == 0) break; }
                    else i++;
                }

                if (depth != 0)
                    return null;

                continue;
            }

            if (word.Length == 0)
            {
                switch (TryReadSpecialLiteral(sql, ref i, out var literal))
                {
                    case SpecialLiteralResult.Read:
                        tokens.Add(literal!);
                        continue;

                    case SpecialLiteralResult.Unterminated:
                        return null;
                }
            }

            if (IsQuote(c))
            {
                var escapes = UsesBackslashEscapes(c, word.Length == 0 ? null : word.ToString(), out var consumePrefix);
                if (consumePrefix)
                    word.Clear();

                Flush();
                i++;
                var terminated = false;
                while (i < sql.Length)
                {
                    if (escapes && sql[i] == '\\') { i += 2; continue; }
                    if (sql[i] == c)
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == c) { i += 2; continue; }
                        i++;
                        terminated = true;
                        break;
                    }

                    i++;
                }

                if (!terminated)
                    return null;

                tokens.Add($"{c}{c}");
                continue;
            }

            if (IsWordChar(c))
            {
                word.Append(c);
                i++;
                continue;
            }

            Flush();
            if (!char.IsWhiteSpace(c))
                tokens.Add(c.ToString());

            i++;
        }

        Flush();
        return tokens;
    }

    /// <summary>
    /// Determines whether the lexed <paramref name="tokens"/> represent a single statement; i.e. there is no further content after a top-level terminating <c>;</c>.
    /// </summary>
    /// <param name="tokens">The tokens (see <see cref="Lex(string)"/>).</param>
    /// <returns><c>true</c> where a single statement; otherwise, <c>false</c>.</returns>
    /// <remarks>Parentheses and <c>BEGIN</c>/<c>CASE</c> ... <c>END</c> blocks are tracked so that a <c>;</c> within a routine body is not treated as top-level; an <c>END</c> followed by a construct terminator
    /// (see <see cref="IsConstructTerminator(string)"/>) closes a construct that did not open a block. Any imbalance results in <c>false</c>.</remarks>
    public bool IsSingleStatement(IReadOnlyList<string> tokens)
    {
        tokens.ThrowIfNull(nameof(tokens));
        var firstStatementToken = tokens.Count > 2 && string.Equals(tokens[0], "CREATE", StringComparison.OrdinalIgnoreCase)
            && string.Equals(tokens[1], "OR", StringComparison.OrdinalIgnoreCase)
            && string.Equals(tokens[2], "REPLACE", StringComparison.OrdinalIgnoreCase)
                ? 3
                : tokens.Count > 2 && string.Equals(tokens[0], "CREATE", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(tokens[1], "OR", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(tokens[2], "ALTER", StringComparison.OrdinalIgnoreCase)
                        ? 3
                        : 1;
        var isRoutineDefinition = tokens.Count > firstStatementToken
            && string.Equals(tokens[0], "CREATE", StringComparison.OrdinalIgnoreCase)
            && tokens[firstStatementToken].ToUpperInvariant() is "FUNCTION" or "PROCEDURE" or "PROC" or "TRIGGER";
        var routineHeaderEnded = false;
        var routineBodyStarted = false;
        var parens = 0;
        var blocks = 0;
        var terminated = false;
        var routineControlBlocks = new Stack<string>();

        for (int i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (terminated)
                return false;

            switch (t.ToUpperInvariant())
            {
                case "(": parens++; break;
                case ")":
                    if (--parens < 0) return false;
                    if (isRoutineDefinition && parens == 0)
                        routineHeaderEnded = true;
                    break;
                case "BEGIN":
                    if (!isRoutineDefinition || !routineHeaderEnded || !IsRoutineBlockOpener(tokens, i, routineBodyStarted)) return false;
                    blocks++;
                    break;
                case "CASE":
                    if (i > 0 && (string.Equals(tokens[i - 1], "AS", StringComparison.OrdinalIgnoreCase) || tokens[i - 1] == "."))
                        return false;
                    blocks++;
                    break;
                case "END":
                    var next = i + 1 < tokens.Count ? tokens[i + 1] : null;
                    if (isRoutineDefinition && next is not null && IsConstructTerminator(next)
                        && routineControlBlocks.Count > 0
                        && string.Equals(routineControlBlocks.Peek(), next, StringComparison.OrdinalIgnoreCase))
                    {
                        routineControlBlocks.Pop();
                        i++;
                    }
                    else
                    {
                        if (string.Equals(next, "CASE", StringComparison.OrdinalIgnoreCase))
                            i++;

                        if (--blocks < 0)
                            return false;
                    }

                    break;

                case ";":
                    if (parens == 0 && blocks == 0)
                        terminated = true;

                    break;
            }

            if (isRoutineDefinition && string.Equals(t, "AS", StringComparison.OrdinalIgnoreCase))
                routineHeaderEnded = true;

            if (isRoutineDefinition && IsRoutineBodyStatement(t))
                routineBodyStarted = true;

            if (isRoutineDefinition && routineBodyStarted && IsRoutineControlBlockOpener(tokens, i))
                routineControlBlocks.Push(t.ToUpperInvariant());
        }

        return parens == 0 && blocks == 0;
    }

    /// <summary>
    /// Indicates whether a line comment starts at the <paramref name="index"/>; defaults to <c>--</c>.
    /// </summary>
    /// <param name="sql">The SQL content.</param>
    /// <param name="index">The current index.</param>
    /// <returns><c>true</c> where a line comment starts; otherwise, <c>false</c>.</returns>
    protected virtual bool IsLineCommentStart(string sql, int index) => sql[index] == '-' && index + 1 < sql.Length && sql[index + 1] == '-';

    /// <summary>
    /// Indicates whether <c>/* */</c> block comments can be nested; defaults to <c>false</c>.
    /// </summary>
    protected virtual bool SupportsNestedBlockComments => false;

    /// <summary>
    /// Indicates whether the block comment starting at the <paramref name="index"/> can be reliably lexed (i.e. it is not conditionally executed); defaults to <c>true</c>.
    /// </summary>
    /// <param name="sql">The SQL content.</param>
    /// <param name="index">The index of the opening <c>/*</c>.</param>
    /// <returns><c>true</c> where it can be lexed; otherwise, <c>false</c> (results in the <see cref="Lex(string)"/> returning <c>null</c>).</returns>
    protected virtual bool CanLexBlockComment(string sql, int index) => true;

    /// <summary>
    /// Attempts to read a dialect-specific special literal (e.g. a dollar-quoted body) starting at the <paramref name="index"/>; only invoked at the start of a word. Defaults to <see cref="SpecialLiteralResult.None"/>.
    /// </summary>
    /// <param name="sql">The SQL content.</param>
    /// <param name="index">The current index; advanced past the literal where <see cref="SpecialLiteralResult.Read"/>, otherwise must be left unchanged.</param>
    /// <param name="token">The placeholder token where <see cref="SpecialLiteralResult.Read"/>.</param>
    /// <returns>The <see cref="SpecialLiteralResult"/>.</returns>
    protected virtual SpecialLiteralResult TryReadSpecialLiteral(string sql, ref int index, out string? token)
    {
        token = null;
        return SpecialLiteralResult.None;
    }

    /// <summary>
    /// Indicates whether the <paramref name="c"/> opens a quoted string or identifier (closed by the same character, and escaped by doubling); defaults to <c>'</c> and <c>"</c>.
    /// </summary>
    /// <param name="c">The character.</param>
    /// <returns><c>true</c> where a quote; otherwise, <c>false</c>.</returns>
    protected virtual bool IsQuote(char c) => c == '\'' || c == '"';

    /// <summary>
    /// Indicates whether backslash escapes apply within the quoted content; defaults to <c>false</c>.
    /// </summary>
    /// <param name="quote">The opening quote character.</param>
    /// <param name="prefix">The word immediately preceding the quote (where any).</param>
    /// <param name="consumePrefix">Indicates whether the <paramref name="prefix"/> is part of the literal (e.g. PostgreSQL <c>E'...'</c>) and should therefore not be output as a token.</param>
    /// <returns><c>true</c> where backslash escapes apply; otherwise, <c>false</c>.</returns>
    protected virtual bool UsesBackslashEscapes(char quote, string? prefix, out bool consumePrefix)
    {
        consumePrefix = false;
        return false;
    }

    /// <summary>
    /// Indicates whether the <paramref name="c"/> is part of a word; defaults to a letter, digit, <c>_</c> or <c>$</c>.
    /// </summary>
    /// <param name="c">The character.</param>
    /// <returns><c>true</c> where a word character; otherwise, <c>false</c>.</returns>
    protected virtual bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '$';

    /// <summary>
    /// Indicates whether the <paramref name="token"/> following an <c>END</c> closes a construct that did not open a block; defaults to <c>IF</c>, <c>LOOP</c>, <c>WHILE</c> and <c>REPEAT</c>.
    /// </summary>
    /// <param name="token">The token following the <c>END</c>.</param>
    /// <returns><c>true</c> where a construct terminator; otherwise, <c>false</c>.</returns>
    protected virtual bool IsConstructTerminator(string token) => token.ToUpperInvariant() is "IF" or "LOOP" or "WHILE" or "REPEAT";

    /// <summary>
    /// Checks whether a BEGIN token can introduce a routine block rather than being an identifier.
    /// </summary>
    protected virtual bool IsRoutineBlockOpener(IReadOnlyList<string> tokens, int index, bool bodyStarted)
    {
        if (!bodyStarted && index + 1 < tokens.Count && string.Equals(tokens[index + 1], "ATOMIC", StringComparison.OrdinalIgnoreCase))
            return true;

        var previous = index > 0 ? tokens[index - 1].ToUpperInvariant() : string.Empty;
        return previous switch
        {
            ")" or "$$" or "ATOMIC" => !bodyStarted,
            "AS" => !bodyStarted,
            "THEN" or "ELSE" or "DO" or "END" or ";" => bodyStarted,
            _ => false
        };
    }

    /// <summary>
    /// Identifies tokens that confirm a routine body has begun.
    /// </summary>
    private static bool IsRoutineBodyStatement(string token)
        => token.ToUpperInvariant() is "SELECT" or "RETURN" or "DECLARE" or "EXEC" or "EXECUTE" or "INSERT" or "UPDATE" or "DELETE" or "WITH" or "IF" or "WHILE" or "LOOP" or "REPEAT" or "PERFORM" or "RAISE";

    /// <summary>
    /// Identifies a routine control construct that has a matching END terminator.
    /// </summary>
    private static bool IsRoutineControlBlockOpener(IReadOnlyList<string> tokens, int index)
    {
        var token = tokens[index].ToUpperInvariant();
        if (token == "IF")
            return index + 1 < tokens.Count && tokens[index + 1] != "(" && HasRoutineControlTerminator(tokens, index, "THEN");

        if (token == "WHILE")
            return HasRoutineControlTerminator(tokens, index, "DO", "LOOP");

        if (token is "LOOP" or "REPEAT")
            return index == 0 || !string.Equals(tokens[index - 1], "END", StringComparison.OrdinalIgnoreCase);

        return false;
    }

    /// <summary>
    /// Checks whether one of the specified routine control terminators appears before the next statement.
    /// </summary>
    private static bool HasRoutineControlTerminator(IReadOnlyList<string> tokens, int index, params string[] terminators)
    {
        for (var i = index + 1; i < tokens.Count && tokens[i] != ";"; i++)
        {
            if (terminators.Contains(tokens[i], StringComparer.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
