using System.Text.RegularExpressions;

namespace CascKit;

/// <summary>Simple wildcard path matching, used to filter entries by <c>Mask</c> options.</summary>
public static class Glob
{
    /// <summary>Compiles a wildcard pattern (<c>*</c> and <c>?</c>) into a case-insensitive regex
    /// matched against a full relative path.</summary>
    public static Regex ToRegex(string pattern)
    {
        string escaped = Regex.Escape(pattern)
            .Replace(@"\*", ".*")
            .Replace(@"\?", ".");
        return new Regex("^" + escaped + "$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }
}
