using Crawler.Domain.Jobs;
using Crawler.Domain.Links;
using Crawler.Domain.Pages;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crawler.Infrastructure.Persistence.Configurations;

internal sealed class CrawlPageConfiguration : IEntityTypeConfiguration<CrawlPage>
{
    public void Configure(EntityTypeBuilder<CrawlPage> builder)
    {
        builder.ToTable("crawl_pages", t =>
        {
            t.HasCheckConstraint("ck_crawl_pages_status", "status IN ('Pending','Completed','Failed','Skipped')");
            t.HasCheckConstraint("ck_crawl_pages_fetch_mode", "fetch_mode IS NULL OR fetch_mode IN ('Static','Rendered')");
            t.HasCheckConstraint("ck_crawl_pages_links", "internal_links >= 0 AND internal_links <= total_links");
            t.HasCheckConstraint("ck_crawl_pages_ratio", "domain_link_ratio >= 0 AND domain_link_ratio <= 1");
        });

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).UseIdentityAlwaysColumn();
        builder.Property(p => p.Url).HasMaxLength(UrlNormalizer.MaxUrlLength);
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(p => p.ContentType).HasMaxLength(255);
        builder.Property(p => p.Title).HasMaxLength(512);
        builder.Property(p => p.Error).HasMaxLength(2000);
        builder.Property(p => p.FetchMode).HasConversion<string>().HasMaxLength(8);

        // The de-duplication key: a normalized URL is crawled at most once per job.
        builder.HasIndex(p => new { p.JobId, p.Url }).IsUnique().HasDatabaseName("ux_crawl_pages_job_id_url");
        builder.HasIndex(p => p.ParentPageId).HasDatabaseName("ix_crawl_pages_parent_page_id");

        builder.HasOne<CrawlJob>().WithMany().HasForeignKey(p => p.JobId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<CrawlPage>().WithMany().HasForeignKey(p => p.ParentPageId).OnDelete(DeleteBehavior.NoAction);
    }
}
