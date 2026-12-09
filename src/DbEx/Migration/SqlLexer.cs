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
    /// <remarks>This is intentionally conservative (fails closed): any ambiguity results in <c>false</c>.
    /// <para>Where <see cref="HasUnquotedRoutineBodies"/> is <c>false</c> any <c>;</c> other than a final terminator results in <c>false</c>.</para>
    /// <para>Otherwise, parentheses and <c>BEGIN</c>/<c>CASE</c>/control-construct ... <c>END</c> blocks of a routine definition are tracked as a typed stack so that a <c>;</c> within the routine body is not treated as top-level;
    /// a qualified <c>END</c> (e.g. <c>END IF</c>; see <see cref="IsConstructTerminator(string)"/>) must close the same construct. The routine body <c>BEGIN</c> is only accepted where preceded solely by the routine header,
    /// return type and characteristics; nested blocks and control constructs are only accepted at a statement boundary (and never within a <c>CASE</c> expression).</para></remarks>
    public bool IsSingleStatement(IReadOnlyList<string> tokens)
    {
        tokens.ThrowIfNull(nameof(tokens));
        var parens = 0;
        if (!HasUnquotedRoutineBodies)
        {
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i] == "(") parens++;
                else if (tokens[i] == ")" && --parens < 0) return false;
                else if (tokens[i] == ";" && i != tokens.Count - 1) return false;
            }

            return parens == 0;
        }

        var firstStatementToken = tokens.Count > 2 && IsToken(tokens, 0, "CREATE") && IsToken(tokens, 1, "OR") && (IsToken(tokens, 2, "REPLACE") || IsToken(tokens, 2, "ALTER")) ? 3 : SkipDefiner(tokens, 1);
        var isRoutineDefinition = tokens.Count > firstStatementToken && IsToken(tokens, 0, "CREATE")
            && tokens[firstStatementToken].ToUpperInvariant() is "FUNCTION" or "PROCEDURE" or "PROC" or "TRIGGER";
        var headerEnd = -1;
        var blocks = new Stack<string>();
        var terminated = false;

        for (int i = 0; i < tokens.Count; i++)
        {
            if (terminated)
                return false;

            var upper = tokens[i].ToUpperInvariant();
            var inCaseExpression = blocks.Count > 0 && blocks.Peek() == CaseExpression;
            switch (upper)
            {
                case "(": parens++; break;
                case ")":
                    if (--parens < 0) return false;
                    if (isRoutineDefinition && parens == 0 && headerEnd < 0)
                        headerEnd = i;

                    break;

                case "ROW":
                    if (isRoutineDefinition && headerEnd < 0 && IsToken(tokens, i - 1, "EACH") && IsToken(tokens, i - 2, "FOR"))
                        headerEnd = i;

                    break;

                case "BEGIN":
                    if (!isRoutineDefinition || headerEnd < 0 || inCaseExpression || IsIdentifierPosition(tokens, i) || IsToken(tokens, i + 1, "(") || IsToken(tokens, i - 1, "FOLLOWS") || IsToken(tokens, i - 1, "PRECEDES"))
                        return false;

                    if (blocks.Count == 0 ? !IsRoutineBodyOpener(tokens, headerEnd, i) : !(IsStatementBoundary(tokens, i) || IsHandlerStatement(tokens, i)))
                        return false;

                    blocks.Push(upper);
                    break;

                case "CASE":
                    if (IsIdentifierPosition(tokens, i))
                        return false;

                    blocks.Push(isRoutineDefinition && blocks.Count > 0 && !inCaseExpression && IsStatementBoundary(tokens, i) ? upper : CaseExpression);
                    break;

                case "END":
                    if (blocks.Count == 0 || IsIdentifierPosition(tokens, i))
                        return false;

                    var open = blocks.Pop();
                    var next = i + 1 < tokens.Count ? tokens[i + 1].ToUpperInvariant() : null;
                    if (next is not null && (next == "CASE" || IsConstructTerminator(next)))
                    {
                        // A qualified END (e.g. END IF, END CASE) must close the same construct.
                        if (open != next)
                            return false;

                        i++;
                    }
                    else if (open is not ("BEGIN" or CaseExpression))
                        return false;

                    // The routine body END may only be followed by an optional label and an optional terminating ';'.
                    if (open == "BEGIN" && blocks.Count == 0)
                    {
                        var j = i + 1;
                        if (j < tokens.Count && tokens[j] != ";") j++;
                        if (j < tokens.Count && tokens[j] == ";") j++;
                        return j == tokens.Count && parens == 0;
                    }

                    break;

                case ";":
                    if (parens == 0 && blocks.Count == 0)
                        terminated = true;

                    break;

                default:
                    if (isRoutineDefinition && blocks.Count > 0 && !inCaseExpression && IsStatementBoundary(tokens, i) && IsRoutineControlBlockOpener(tokens, i))
                        blocks.Push(upper);

                    break;
            }
        }

        return parens == 0 && blocks.Count == 0;
    }

    /// <summary>
    /// Indicates whether routine bodies can contain unquoted statements (each terminated by a <c>;</c>) requiring block tracking; defaults to <c>true</c>.
    /// </summary>
    /// <remarks>Where <c>false</c> (e.g. routine bodies are always quoted), any <c>;</c> other than a final terminator results in <see cref="IsSingleStatement(IReadOnlyList{string})"/> returning <c>false</c>.</remarks>
    protected virtual bool HasUnquotedRoutineBodies => true;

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
    /// Indicates whether the <paramref name="c"/> is part of a word; defaults to an ASCII letter or digit, <c>_</c>, <c>$</c>, or any non-ASCII character (consistent with PostgreSQL and MySQL unquoted identifiers).
    /// </summary>
    /// <param name="c">The character.</param>
    /// <returns><c>true</c> where a word character; otherwise, <c>false</c>.</returns>
    protected virtual bool IsWordChar(char c) => char.IsAsciiLetterOrDigit(c) || c == '_' || c == '$' || c >= '\u0080';

    /// <summary>
    /// Indicates whether the <paramref name="token"/> is a procedural control construct (opened at a routine-body statement boundary and closed by <c>END</c> <paramref name="token"/>); defaults to <c>IF</c>, <c>LOOP</c>, <c>WHILE</c> and <c>REPEAT</c>.
    /// </summary>
    /// <param name="token">The token following the <c>END</c>.</param>
    /// <returns><c>true</c> where a construct terminator; otherwise, <c>false</c>.</returns>
    protected virtual bool IsConstructTerminator(string token) => token.ToUpperInvariant() is "IF" or "LOOP" or "WHILE" or "REPEAT";

    /// <summary>
    /// Gets the internal block type for a <c>CASE</c> expression (as distinct from a <c>CASE</c> statement).
    /// </summary>
    private const string CaseExpression = "CASE()";

    /// <summary>
    /// Data type, routine characteristic and trigger order words that may appear between the routine header and the routine body <c>BEGIN</c>.
    /// </summary>
    private static readonly HashSet<string> _routineBodyPrefixWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "RETURNS", "COMMENT", "LANGUAGE", "SQL", "NOT", "DETERMINISTIC", "CONTAINS", "NO", "READS", "MODIFIES", "DATA", "SECURITY", "DEFINER", "INVOKER",
        "INT", "INTEGER", "TINYINT", "SMALLINT", "MEDIUMINT", "BIGINT", "BOOL", "BOOLEAN", "BIT", "DECIMAL", "DEC", "NUMERIC", "FIXED", "FLOAT", "DOUBLE", "PRECISION", "REAL",
        "DATE", "DATETIME", "TIMESTAMP", "TIME", "YEAR", "CHAR", "VARCHAR", "BINARY", "VARBINARY", "TEXT", "TINYTEXT", "MEDIUMTEXT", "LONGTEXT",
        "BLOB", "TINYBLOB", "MEDIUMBLOB", "LONGBLOB", "JSON", "UNSIGNED", "SIGNED", "ZEROFILL", "CHARACTER", "SET", "CHARSET", "COLLATE", "FOLLOWS", "PRECEDES",
        "(", ")", ",", "''", "``", "\"\""
    };

    /// <summary>
    /// Checks whether the token at the index is the specified keyword (case-insensitive).
    /// </summary>
    private static bool IsToken(IReadOnlyList<string> tokens, int index, string keyword) => index >= 0 && index < tokens.Count && string.Equals(tokens[index], keyword, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Checks whether the keyword at the index is in an identifier position (qualified name part or alias); i.e. it can not be relied upon as a keyword.
    /// </summary>
    private static bool IsIdentifierPosition(IReadOnlyList<string> tokens, int index) => index > 0 && (tokens[index - 1] == "." || IsToken(tokens, index - 1, "AS"));

    /// <summary>
    /// Checks whether the token at the index starts a statement within a routine body; a <c>DO</c> is only a boundary where it is part of a <c>WHILE ... DO</c> (versus a <c>DO</c> statement).
    /// </summary>
    private static bool IsStatementBoundary(IReadOnlyList<string> tokens, int index)
    {
        if (index <= 0)
            return false;

        var previous = tokens[index - 1].ToUpperInvariant();
        return previous == "DO" ? !IsStatementBoundary(tokens, index - 1) : previous is ";" or "BEGIN" or "THEN" or "ELSE" or "LOOP" or "REPEAT" or ":";
    }

    /// <summary>
    /// Skips an optional <c>DEFINER = user</c> clause (e.g. <c>DEFINER=`root`@`localhost`</c> or <c>DEFINER=CURRENT_USER</c>) returning the index of the next token.
    /// </summary>
    private static int SkipDefiner(IReadOnlyList<string> tokens, int index)
    {
        if (!IsToken(tokens, index, "DEFINER") || !IsToken(tokens, index + 1, "="))
            return index;

        var i = index + 3;
        if (IsToken(tokens, index + 2, "CURRENT_USER"))
            return IsToken(tokens, i, "(") && IsToken(tokens, i + 1, ")") ? i + 2 : i;

        return IsToken(tokens, i, "@") ? i + 2 : i;
    }

    /// <summary>
    /// Checks whether the BEGIN at the index is the routine body opener; i.e. only the return type, characteristics (or trigger order) appear between the header end and the BEGIN.
    /// </summary>
    private static bool IsRoutineBodyOpener(IReadOnlyList<string> tokens, int headerEnd, int index)
    {
        // A labelled body (label: BEGIN ... END label).
        if (index - headerEnd > 2 && tokens[index - 1] == ":")
            index -= 2;

        for (var i = headerEnd + 1; i < index; i++)
        {
            var t = tokens[i];
            if (_routineBodyPrefixWords.Contains(t) || t.All(char.IsAsciiDigit))
                continue;

            // Charset/collation names, and trigger order names, are user-defined.
            if (IsToken(tokens, i - 1, "CHARSET") || IsToken(tokens, i - 1, "COLLATE") || IsToken(tokens, i - 1, "FOLLOWS") || IsToken(tokens, i - 1, "PRECEDES")
                || (IsToken(tokens, i - 1, "SET") && IsToken(tokens, i - 2, "CHARACTER")))
                continue;

            return false;
        }

        return true;
    }

    /// <summary>
    /// Checks whether the BEGIN at the index is the statement of a handler declaration; i.e. immediately follows the condition list (<c>DECLARE ... HANDLER FOR condition[, ...] BEGIN</c>).
    /// </summary>
    private static bool IsHandlerStatement(IReadOnlyList<string> tokens, int index)
    {
        var i = index - 1;
        while (i >= 0 && tokens[i] is not (";" or "(" or ")") && !IsToken(tokens, i, "BEGIN"))
            i--;

        if (!IsToken(tokens, i + 1, "DECLARE"))
            return false;

        var j = i + 2;
        while (j < index && !(IsToken(tokens, j, "HANDLER") && IsToken(tokens, j + 1, "FOR")))
            j++;

        // Each condition is SQLSTATE [VALUE] 'state', NOT FOUND, or a single word (error code, SQLWARNING, SQLEXCEPTION, or condition name); separated by commas.
        for (j += 2; j < index; j++)
        {
            if (IsToken(tokens, j, "SQLSTATE"))
                j += IsToken(tokens, j + 1, "VALUE") ? 2 : 1;
            else if (IsToken(tokens, j, "NOT") && IsToken(tokens, j + 1, "FOUND"))
                j++;

            if (j >= index || tokens[j] is "," or ";" or "(" or ")" or "=")
                return false;

            if (j + 1 == index)
                return true;

            if (tokens[++j] != ",")
                return false;
        }

        return false;
    }

    /// <summary>
    /// Identifies a routine control construct (with a matching qualified END); the caller must have confirmed a routine-body statement boundary.
    /// </summary>
    private bool IsRoutineControlBlockOpener(IReadOnlyList<string> tokens, int index)
    {
        var token = tokens[index].ToUpperInvariant();
        if (!IsConstructTerminator(token))
            return false;

        return token switch
        {
            "IF" => HasRoutineControlTerminator(tokens, index, "THEN"),
            "WHILE" => HasRoutineControlTerminator(tokens, index, "DO", "LOOP"),
            _ => true
        };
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