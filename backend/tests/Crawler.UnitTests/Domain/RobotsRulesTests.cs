using Crawler.Domain.Links;

namespace Crawler.UnitTests.Domain;

public sealed class RobotsRulesTests
{
    private const string Token = "CrawlerBot";

    private static bool Allowed(string robots, string path) =>
        RobotsRules.Parse(robots, Token).IsAllowed(new Uri("https://example.com" + path));

    [Theory]
    [InlineData("/private/x", false)]
    [InlineData("/private", true)] // "/private/" does not match "/private"
    [InlineData("/public", true)]
    [InlineData("/", true)]
    public void Disallow_matches_by_prefix(string path, bool expected) =>
        Assert.Equal(expected, Allowed("User-agent: *\nDisallow: /private/\n", path));

    [Theory]
    [InlineData("/shop/cart", false)]
    [InlineData("/shop/help.html", true)] // longer Allow wins over shorter Disallow
    [InlineData("/shop/", false)]
    public void The_longest_matching_rule_wins(string path, bool expected) =>
        Assert.Equal(expected, Allowed("User-agent: *\nDisallow: /shop/\nAllow: /shop/help.html\n", path));

    [Fact]
    public void On_a_tie_allow_wins() =>
        Assert.True(Allowed("User-agent: *\nDisallow: /page\nAllow: /page\n", "/page"));

    [Theory]
    [InlineData("/a/b.pdf", false)]
    [InlineData("/a/b.pdf?x=1", true)] // "$" anchors the end
    [InlineData("/search?q=1", false)]
    [InlineData("/searching", true)]
    public void Supports_wildcards_and_end_anchors(string path, bool expected) =>
        Assert.Equal(expected, Allowed("User-agent: *\nDisallow: /*.pdf$\nDisallow: /search?\n", path));

    [Fact]
    public void A_group_for_the_crawler_replaces_the_wildcard_group()
    {
        const string robots = """
            User-agent: *
            Disallow: /

            User-agent: crawlerbot
            Disallow: /admin/
            """;

        Assert.True(Allowed(robots, "/blog/"));
        Assert.False(Allowed(robots, "/admin/users"));
    }

    [Fact]
    public void An_empty_group_for_the_crawler_allows_everything() =>
        Assert.True(Allowed("User-agent: *\nDisallow: /\n\nUser-agent: CrawlerBot\nDisallow:\n", "/anything"));

    [Fact]
    public void Groups_for_other_crawlers_do_not_apply() =>
        Assert.True(Allowed("User-agent: Googlebot\nDisallow: /\n", "/page"));

    [Fact]
    public void Consecutive_user_agent_lines_share_one_group()
    {
        const string robots = "User-agent: Googlebot\nUser-agent: CrawlerBot\nDisallow: /tmp/\n";

        Assert.False(Allowed(robots, "/tmp/file"));
    }

    [Fact]
    public void Comments_unknown_lines_and_case_of_keys_are_handled()
    {
        const string robots = """
            # site rules
            USER-AGENT: *   # everyone
            crawl-delay: 10
            Sitemap: https://example.com/sitemap.xml
            DISALLOW: /secret # keep out
            """;

        Assert.False(Allowed(robots, "/secret/1"));
        Assert.True(Allowed(robots, "/open"));
    }

    [Fact]
    public void Robots_txt_itself_is_always_allowed() =>
        Assert.True(Allowed("User-agent: *\nDisallow: /\n", "/robots.txt"));

    [Fact]
    public void Non_ascii_patterns_match_percent_encoded_paths() =>
        Assert.False(Allowed("User-agent: *\nDisallow: /каталог/\n", "/%D0%BA%D0%B0%D1%82%D0%B0%D0%BB%D0%BE%D0%B3/1"));

    [Fact]
    public void Reports_the_deciding_rule()
    {
        var rules = RobotsRules.Parse("User-agent: *\nDisallow: /private/\n", Token);

        Assert.False(rules.IsAllowed(new Uri("https://example.com/private/a"), out var rule));
        Assert.Equal("Disallow: /private/", rule);
    }

    [Fact]
    public void Allow_all_and_disallow_all()
    {
        Assert.True(RobotsRules.AllowAll.IsAllowed(new Uri("https://example.com/x")));
        Assert.False(RobotsRules.DisallowAll.IsAllowed(new Uri("https://example.com/x")));
    }
}
