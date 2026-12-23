namespace Trekky.Modules.GitHub.Domain;

/// <summary>Cuts text from GitHub to a column's length without splitting a surrogate pair, which Postgres would refuse.</summary>
internal static class TextFit
{
    /// <summary><paramref name="text"/>, or its first <paramref name="maxLength"/> characters, one fewer when the cut would split a pair.</summary>
    public static string Cut(string text, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= maxLength)
        {
            return text;
        }

        var length = char.IsHighSurrogate(text[maxLength - 1]) ? maxLength - 1 : maxLength;
        return text[..length];
    }

    /// <summary>As <see cref="Cut"/>, ending with <c>…</c> when it was cut.</summary>
    public static string Ellipsis(string text, int maxLength)
        => text.Length <= maxLength ? text : Cut(text, maxLength - 1) + "…";
}
