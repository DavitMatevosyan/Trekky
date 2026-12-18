using Microsoft.EntityFrameworkCore;
using Trekky.Modules.Links.Domain;
using Trekky.Persistence.Outbox;

namespace Trekky.Modules.Links.Persistence;

/// <summary>The links schema: <c>link</c> and the module's <c>outbox</c> (ADR-0043, docs/tech/data-model.md).</summary>
internal sealed class LinksDbContext(DbContextOptions<LinksDbContext> options) : DbContext(options)
{
    public const string Schema = "links";

    public const string LinksTable = "link";

    /// <summary>One link per pair of ends in an organization; a violation means "already linked" (409).</summary>
    public const string PairIndexName = "ux_link_org_pair";

    public DbSet<Link> Links => Set<Link>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.AddOutbox();

        modelBuilder.Entity<Link>(link =>
        {
            link.ToTable(LinksTable);
            link.HasKey(l => l.Id);
            link.Property(l => l.Id).ValueGeneratedNever();
            link.Property(l => l.FromType).HasMaxLength(Link.TypeMaxLength).IsRequired();
            link.Property(l => l.FromKey).HasMaxLength(Link.KeyMaxLength);
            link.Property(l => l.FromUrl).HasMaxLength(Link.UrlMaxLength);
            link.Property(l => l.ToType).HasMaxLength(Link.TypeMaxLength).IsRequired();
            link.Property(l => l.ToKey).HasMaxLength(Link.KeyMaxLength);
            link.Property(l => l.ToUrl).HasMaxLength(Link.UrlMaxLength);

            // NULLS NOT DISTINCT: two links between the same ends are one link, keys or not.
            link.HasIndex(l => new { l.OrgId, l.FromType, l.FromId, l.ToType, l.ToId, l.ToKey })
                .HasDatabaseName(PairIndexName)
                .IsUnique()
                .AreNullsDistinct(false);

            // The other direction: what links to a doc (or any target).
            link.HasIndex(l => new { l.OrgId, l.ToType, l.ToId, l.ToKey }).HasDatabaseName("ix_link_org_to");
        });
    }
}
