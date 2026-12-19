using Crawler.Domain.Links;
using Crawler.Domain.Pages;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crawler.Infrastructure.Persistence.Configurations;

internal sealed class PageEdgeConfiguration : IEntityTypeConfiguration<PageEdge>
{
    public void Configure(EntityTypeBuilder<PageEdge> builder)
    {
        builder.ToTable("page_edges");

        // Natural key doubles as the idempotency guard: re-inserting the same edge is a no-op (ON CONFLICT DO NOTHING).
        builder.HasKey(e => new { e.PageId, e.TargetUrl });
        builder.Property(e => e.TargetUrl).HasMaxLength(UrlNormalizer.MaxUrlLength);
        builder.HasOne<CrawlPage>().WithMany().HasForeignKey(e => e.PageId).OnDelete(DeleteBehavior.Cascade);
    }
}
