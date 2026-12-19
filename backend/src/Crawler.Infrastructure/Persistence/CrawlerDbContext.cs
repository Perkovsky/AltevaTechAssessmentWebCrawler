using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Crawler.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Infrastructure.Persistence;

public sealed class CrawlerDbContext(DbContextOptions<CrawlerDbContext> options) : DbContext(options)
{
    public DbSet<CrawlJob> CrawlJobs => Set<CrawlJob>();
    public DbSet<CrawlPage> CrawlPages => Set<CrawlPage>();
    public DbSet<PageEdge> PageEdges => Set<PageEdge>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CrawlerDbContext).Assembly);
    }
}
