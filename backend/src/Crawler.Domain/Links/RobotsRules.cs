using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Crawler.Domain.Links;

/// <summary>
/// The <c>robots.txt</c> rules that apply to one crawler, per RFC 9309 (minimal: <c>Allow</c>/<c>Disallow</c> only;
/// <c>Crawl-delay</c> and <c>Sitemap</c> are ignored).
/// <list type="bullet">
/// <item>The groups whose <c>User-agent</c> equals the crawler's product token (case-insensitive) apply; if there
/// are none, the <c>*</c> groups; if there are none either, everything is allowed. Matching groups are merged.</item>
/// <item>The rule with the longest matching pattern wins; on a tie, <c>Allow</c> wins. <c>*</c> matches any
/// sequence of characters and a trailing <c>$</c> anchors the end. An empty <c>Disallow</c> allows everything.</item>
/// <item><c>/robots.txt</c> itself is always allowed.</item>
/// </list>
/// </summary>
public sealed class RobotsRules
{
    /// <summary>RFC 9309: crawlers must parse at least 500 KiB; anything after that may be ignored.</summary>
    public const int MaxBytes = 500 * 1024;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    private readonly IReadOnlyList<Rule> rules;

    private RobotsRules(IReadOnlyList<Rule> rules) => this.rules = rules;

    public static RobotsRules AllowAll { get; } = new([]);

    public static RobotsRules DisallowAll { get; } = new([new Rule(false, "/", BuildPattern("/"))]);

    public static RobotsRules Parse(string content, string productToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(productToken);

        var specific = new List<Rule>();
        var wildcard = new List<Rule>();
        var agents = new List<string>();
        var groupHasRules = false;

        foreach (var rawLine in content.Split('\n'))
        {
            var line = StripComment(rawLine).Trim();
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            var key = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();

            if (key.Equals("user-agent", StringComparison.OrdinalIgnoreCase))
            {
                if (groupHasRules)
                {
                    agents.Clear(); // a user-agent line after rules starts a new group
                    groupHasRules = false;
                }

                agents.Add(value);
            }
            else if (key.Equals("allow", StringComparison.OrdinalIgnoreCase) || key.Equals("disallow", StringComparison.OrdinalIgnoreCase))
            {
                groupHasRules = true;
                if (value.Length == 0 || agents.Count == 0)
                {
                    continue; // an empty rule matches nothing; rules before any user-agent belong to no group
                }

                var rule = new Rule(key.Equals("allow", StringComparison.OrdinalIgnoreCase), value, BuildPattern(value));
                if (agents.Any(a => a.Equals(productToken, StringComparison.OrdinalIgnoreCase)))
                {
                    specific.Add(rule);
                }
                else if (agents.Contains("*"))
                {
                    wildcard.Add(rule);
                }
            }
        }

        var applicable = specific.Count > 0 || HasGroupFor(content, productToken) ? specific : wildcard;
        return new RobotsRules(applicable);
    }

    /// <summary>Whether <paramref name="url"/> may be crawled; <paramref name="matchedRule"/> is the deciding rule.</summary>
    public bool IsAllowed(Uri url, out string? matchedRule)
    {
        ArgumentNullException.ThrowIfNull(url);
        matchedRule = null;
        var path = url.PathAndQuery;
        if (path.Equals("/robots.txt", StringComparison.Ordinal))
        {
            return true;
        }

        Rule? best = null;
        foreach (var rule in rules)
        {
            if ((best is null || rule.Value.Length > best.Value.Length || (rule.Value.Length == best.Value.Length && rule.Allow && !best.Allow))
                && rule.Pattern.IsMatch(path))
            {
                best = rule;
            }
        }

        if (best is null)
        {
            return true;
        }

        matchedRule = $"{(best.Allow ? "Allow" : "Disallow")}: {best.Value}";
        return best.Allow;
    }

    public bool IsAllowed(Uri url) => IsAllowed(url, out _);

    // A group naming the crawler takes precedence over "*" even when it has no rules (it then allows everything).
    private static bool HasGroupFor(string content, string productToken) =>
        content.Split('\n').Select(l => StripComment(l).Trim()).Any(l =>
            l.StartsWith("user-agent", StringComparison.OrdinalIgnoreCase)
            && l.IndexOf(':', StringComparison.Ordinal) is var colon and > 0
            && l[(colon + 1)..].Trim().Equals(productToken, StringComparison.OrdinalIgnoreCase));

    private static string StripComment(string line)
    {
        var hash = line.IndexOf('#', StringComparison.Ordinal);
        return hash >= 0 ? line[..hash] : line;
    }

    // Patterns are compared against the percent-encoded path, so non-ASCII characters in them are encoded first.
    private static Regex BuildPattern(string value)
    {
        var anchored = value.EndsWith('$');
        var body = anchored ? value[..^1] : value;

        var regex = new StringBuilder("^");
        foreach (var part in PercentEncodeNonAscii(body).Split('*'))
        {
            regex.Append(Regex.Escape(part)).Append(".*");
        }

        regex.Length -= 2; // the last ".*" was not a wildcard
        if (anchored)
        {
            regex.Append('$');
        }

        return new Regex(regex.ToString(), RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, MatchTimeout);
    }

    private static string PercentEncodeNonAscii(string value)
    {
        if (value.All(char.IsAscii))
        {
            return value;
        }

        var builder = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            builder.Append(b < 0x80 ? ((char)b).ToString() : "%" + b.ToString("X2", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }

    private sealed record Rule(bool Allow, string Value, Regex Pattern);
}
