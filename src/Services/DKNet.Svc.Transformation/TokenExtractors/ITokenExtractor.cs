namespace DKNet.Svc.Transformation.TokenExtractors;

/// <summary>
///     Interface for TokenExtractor operations.
/// </summary>
public interface ITokenExtractor
{
    #region Methods

    /// <summary>
    ///     Extract token from string.
    /// </summary>
    /// <param name="templateString"></param>
    /// <returns></returns>
    IReadOnlyCollection<IToken> Extract(string templateString);

    /// <summary>
    ///     Extract token from string.
    /// </summary>
    /// <param name="templateString"></param>
    /// <returns></returns>
    Task<IReadOnlyCollection<IToken>> ExtractAsync(string templateString);

    #endregion
}

internal sealed class TokenExtractor(ITokenDefinition definition) : ITokenExtractor
{
    #region Properties

    private ITokenDefinition Definition { get; } = definition ?? throw new ArgumentNullException(nameof(definition));

    #endregion

    #region Methods

    public IReadOnlyCollection<IToken> Extract(string templateString) => ExtractCore(templateString);

    public Task<IReadOnlyCollection<IToken>> ExtractAsync(string templateString)
    {
        return Task.Run(() => ExtractCore(templateString));
    }

    private IReadOnlyCollection<IToken> ExtractCore(string templateString)
    {
        if (string.IsNullOrWhiteSpace(templateString)) return [];

        var list = new List<IToken>();

        // Use Span<char> for efficient substring operations
        var span = templateString.AsSpan();
        var beginTag = Definition.BeginTag.AsSpan();
        var endTag = Definition.EndTag.AsSpan();
        var length = span.Length;

        // Find the first occurrence of the begin tag
        var beginIndex = span.IndexOf(beginTag);

        while (beginIndex >= 0 && beginIndex < length)
        {
            // If the next characters are also a begin tag, skip to avoid nested or repeated openers
            if (beginIndex < length - beginTag.Length &&
                span.Slice(beginIndex + beginTag.Length, beginTag.Length)
                    .Equals(beginTag, StringComparison.OrdinalIgnoreCase))
            {
                beginIndex += beginTag.Length;
                continue;
            }

            beginIndex = ReadToken(templateString, span, beginTag, endTag, beginIndex, list);
        }

        return list;
    }

    // Adds the token opening at beginIndex to list when the definition accepts it, and returns where the next
    // begin tag starts, or -1 when the scan is over.
    private int ReadToken(
        string templateString,
        ReadOnlySpan<char> span,
        ReadOnlySpan<char> beginTag,
        ReadOnlySpan<char> endTag,
        int beginIndex,
        List<IToken> list)
    {
        // Find the end tag after the current begin tag
        var endIndex = span[beginIndex..].IndexOf(endTag);
        if (endIndex < 0) return -1;

        endIndex += beginIndex; // adjust to absolute position in the span
        if (endIndex <= beginIndex) return -1;

        // Calculate the full token length (from begin to end tag)
        var tokenLength = endIndex - beginIndex + endTag.Length;
        var tokenStr = span.Slice(beginIndex, tokenLength).ToString();

        // Validate the token using the definition
        if (Definition.IsToken(tokenStr))
        {
            list.Add(new TokenResult(Definition, tokenStr, templateString, beginIndex));

            // Move to the next begin tag after the current token
            var afterToken = endIndex + endTag.Length;
            var next = span[afterToken..].IndexOf(beginTag);
            return next >= 0 ? next + afterToken : -1;
        }

        // If not a valid token, search for the next begin tag from the next character
        var nextSearchStart = beginIndex + 1;
        if (nextSearchStart >= span.Length) return -1;

        var nextBegin = span[nextSearchStart..].IndexOf(beginTag);
        return nextBegin >= 0 ? nextBegin + nextSearchStart : -1;
    }

    #endregion
}