using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Crawler.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddJsRendering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "fetch_mode",
                table: "crawl_pages",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "render_requested_at",
                table: "crawl_pages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "js_rendering_detected",
                table: "crawl_jobs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "render_mode",
                table: "crawl_jobs",
                type: "character varying(8)",
                maxLength: 8,
                nullable: false,
                defaultValue: "Never"); // jobs created before this migration were crawled with plain HTTP only

            // Pages processed before this migration were fetched with plain HTTP.
            migrationBuilder.Sql("UPDATE crawl_pages SET fetch_mode = 'Static' WHERE processed_at IS NOT NULL;");

            migrationBuilder.AddCheckConstraint(
                name: "ck_crawl_pages_fetch_mode",
                table: "crawl_pages",
                sql: "fetch_mode IS NULL OR fetch_mode IN ('Static','Rendered')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_crawl_jobs_render_mode",
                table: "crawl_jobs",
                sql: "render_mode IN ('Auto','Always','Never')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_crawl_pages_fetch_mode",
                table: "crawl_pages");

            migrationBuilder.DropCheckConstraint(
                name: "ck_crawl_jobs_render_mode",
                table: "crawl_jobs");

            migrationBuilder.DropColumn(
                name: "fetch_mode",
                table: "crawl_pages");

            migrationBuilder.DropColumn(
                name: "render_requested_at",
                table: "crawl_pages");

            migrationBuilder.DropColumn(
                name: "js_rendering_detected",
                table: "crawl_jobs");

            migrationBuilder.DropColumn(
                name: "render_mode",
                table: "crawl_jobs");
        }
    }
}
