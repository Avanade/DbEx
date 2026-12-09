namespace DbEx.MySql.Migration;

/// <summary>
/// Provides the MySQL <see cref="SqlLexer"/>; adds <c>#</c> line comments, <c>--</c> line comments requiring trailing whitespace, <c>`backtick`</c> identifiers, and backslash escapes within strings.
/// </summary>
/// <remarks>Executable comments (<c>/*!</c>) are conditionally executed and therefore can not be reliably lexed.</remarks>
public class MySqlSqlLexer : SqlLexer
{
    /// <summary>
    /// Gets the default instance.
    /// </summary>
    public static MySqlSqlLexer Default { get; } = new();

    /// <inheritdoc/>
    protected override bool IsLineCommentStart(string sql, int index)
        => sql[index] == '#' || (base.IsLineCommentStart(sql, index) && (index + 2 >= sql.Length || sql[index + 2] <= ' ' || sql[index + 2] == '\u007f'));

    /// <inheritdoc/>
    /// <remarks>Also excludes MariaDB executable comments (<c>/*M!</c>).</remarks>
    protected override bool CanLexBlockComment(string sql, int index)
        => !(index + 2 < sql.Length && (sql[index + 2] == '!' || (sql[index + 2] == 'M' && index + 3 < sql.Length && sql[index + 3] == '!')));

    /// <inheritdoc/>
    /// <remarks>Also includes <c>@</c> (user and system variables).</remarks>
    protected override bool IsWordChar(char c) => c == '@' || base.IsWordChar(c);

    /// <inheritdoc/>
    protected override bool IsQuote(char c) => c == '`' || base.IsQuote(c);

    /// <inheritdoc/>
    protected override bool UsesBackslashEscapes(char quote, string? prefix, out bool consumePrefix)
    {
        consumePrefix = false;
        return quote != '`';
    }
}
