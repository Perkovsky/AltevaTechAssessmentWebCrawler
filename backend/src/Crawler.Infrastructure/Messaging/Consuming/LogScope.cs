using System.Globalization;

namespace Crawler.Infrastructure.Messaging.Consuming;

/// <summary>Structured logging scope whose ToString is human-readable (used as the scope "Message" in JSON logs).</summary>
internal sealed class LogScope : List<KeyValuePair<string, object?>>
{
    public LogScope Add(string key, object? value)
    {
        Add(new KeyValuePair<string, object?>(key, value));
        return this;
    }

    public override string ToString() =>
        string.Join(", ", this.Select(kv => string.Create(CultureInfo.InvariantCulture, $"{kv.Key}:{kv.Value}")));
}
