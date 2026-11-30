using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace BlightBlossom.Disease
{
    /// <summary>Case-insensitive glob matching: "*" = any run of characters, "?" = one character.</summary>
    public static class Wildcard
    {
        static readonly ConcurrentDictionary<string, Regex> cache = new ConcurrentDictionary<string, Regex>();

        public static bool Match(string pattern, string text)
        {
            if (string.IsNullOrEmpty(pattern) || text == null) return false;
            var rx = cache.GetOrAdd(pattern, p => new Regex(
                "^" + Regex.Escape(p.ToLowerInvariant()).Replace("\\*", ".*").Replace("\\?", ".") + "$",
                RegexOptions.Compiled | RegexOptions.CultureInvariant));
            return rx.IsMatch(text.ToLowerInvariant());
        }
    }
}
