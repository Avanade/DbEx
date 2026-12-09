namespace DbEx.Postgres.Migration;

/// <summary>
/// Provides the PostgreSQL <see cref="SqlLexer"/>; adds nested block comments, dollar-quoted bodies (<c>$$...$$</c> or <c>$tag$...$tag$</c>), and backslash escapes within <c>E'...'</c> strings.
/// </summary>
public class PostgresSqlLexer : SqlLexer
{
    /// <summary>
    /// Gets the default instance.
    /// </summary>
    public static PostgresSqlLexer Default { get; } = new();

    /// <inheritdoc/>
    protected override bool SupportsNestedBlockComments => true;

    /// <inheritdoc/>
    protected override SpecialLiteralResult TryReadSpecialLiteral(string sql, ref int index, out string? token)
    {
        token = null;
        var next = index + 1 < sql.Length ? sql[index + 1] : '\0';
        // Tag characters are consistent with the PostgreSQL scanner: [A-Za-z\200-\377_] then [A-Za-z\200-\377_0-9].
        if (sql[index] != '$' || !(next == '$' || char.IsAsciiLetter(next) || next == '_' || next >= '\u0080'))
            return SpecialLiteralResult.None;

        var end = index + 1;
        while (end < sql.Length && (char.IsAsciiLetterOrDigit(sql[end]) || sql[end] == '_' || sql[end] >= '\u0080'))
            end++;

        if (end >= sql.Length || sql[end] != '$')
            return SpecialLiteralResult.None;

        var tag = sql[index..(end + 1)];
        var close = sql.IndexOf(tag, end + 1, StringComparison.Ordinal);
        if (close < 0)
            return SpecialLiteralResult.Unterminated;

        token = "$$";
        index = close + tag.Length;
        return SpecialLiteralResult.Read;
    }

    /// <inheritdoc/>
    protected override bool UsesBackslashEscapes(char quote, string? prefix, out bool consumePrefix)
    {
        consumePrefix = quote == '\'' && prefix is "E" or "e";
        return consumePrefix || base.UsesBackslashEscapes(quote, prefix, out _);
    }

    /// <summary>
    /// Procedural (PL/pgSQL) bodies are dollar-quoted (and therefore a single placeholder token); an unquoted multi-statement <c>BEGIN ATOMIC</c> body is therefore (conservatively) not considered a single statement.
    /// </summary>
    protected override bool HasUnquotedRoutineBodies => false;
}
