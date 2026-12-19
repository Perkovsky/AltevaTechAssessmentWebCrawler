using Crawler.Domain.Jobs;
using Crawler.Domain.Links;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crawler.Infrastructure.Persistence.Configurations;

internal sealed class CrawlJobConfiguration : IEntityTypeConfiguration<CrawlJob>
{
    public void Configure(EntityTypeBuilder<CrawlJob> builder)
    {
        builder.ToTable("crawl_jobs", t =>
        {
            t.HasCheckConstraint("ck_crawl_jobs_status", "status IN ('Pending','Running','Completed','Failed','Canceled')");
            t.HasCheckConstraint("ck_crawl_jobs_limits", "max_depth >= 0 AND max_pages >= 1");
            t.HasCheckConstraint("ck_crawl_jobs_render_mode", "render_mode IN ('Auto','Always','Never')");
            t.HasCheckConstraint("ck_crawl_jobs_counters", "pages_processed >= 0 AND pages_failed >= 0 AND pages_processed <= pages_total AND pages_total <= max_pages");
        });

        builder.HasKey(j => j.Id);
        builder.Property(j => j.Id).ValueGeneratedNever();
        builder.Property(j => j.RootUrl).HasMaxLength(UrlNormalizer.MaxUrlLength);
        builder.Property(j => j.RootHost).HasMaxLength(255);
        builder.Property(j => j.CanonicalHost).HasMaxLength(255);
        builder.Property(j => j.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(j => j.FailureReason).HasMaxLength(2000);
        builder.Property(j => j.RenderMode).HasConversion<string>().HasMaxLength(8);

        // History screen: ORDER BY created_at DESC, id DESC with keyset pagination.
        builder.HasIndex(j => new { j.CreatedAt, j.Id })
            .IsDescending(true, true)
            .HasDatabaseName("ix_crawl_jobs_created_at_id");

        // Stalled-job watchdog only looks at active jobs; a partial index keeps it tiny.
        builder.HasIndex(j => j.UpdatedAt)
            .HasFilter("status IN ('Pending','Running')")
            .HasDatabaseName("ix_crawl_jobs_active_updated_at");
    }
}
