using System.Text.Json;
using System.Text.Json.Serialization;
using Crawler.Application.Crawling;

namespace Crawler.Infrastructure.Messaging;

/// <summary>Source-generated (reflection-free) serializer for message contracts. camelCase JSON.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(CrawlPageMessage))]
public sealed partial class MessagingJsonContext : JsonSerializerContext;
