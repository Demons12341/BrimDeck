namespace BrimDeck.Protocol;

// A session id a tool reported, before it is put in a path or a database query: ASCII letters and digits, '-' and (where the
// tool uses it) '_', within the lengths that tool's ids have. Nothing else can reach a path or a query from it.
public static class SessionIds
{
    public static bool IsSafe(string? id, int min = 1, int max = 128, bool underscore = true)
        => id is not null && id.Length >= min && id.Length <= max
            && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || underscore && c == '_');
}
