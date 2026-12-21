
using ConstructionSite;
using Microsoft.EntityFrameworkCore;

namespace ConstructionSite.Data;

public class ApplicationDbContext : DbContext
{
    public ApplicationDbContext(
        DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    // Database tables
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<Worker> Workers => Set<Worker>();
    public DbSet<Material> Materials => Set<Material>();
    public DbSet<Equipment> Equipment => Set<Equipment>();
    public DbSet<WorkTask> Tasks => Set<WorkTask>();
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Company configuration
        modelBuilder.Entity<Company>(entity =>
        {
            entity.HasKey(c => c.Id);

            entity.Property(c => c.Name)
                .IsRequired()
                .HasMaxLength(150);

            entity.HasIndex(c => c.Name);
        });

        // Site configuration
        modelBuilder.Entity<Site>(entity =>
        {
            entity.HasKey(s => s.Id);

            entity.Property(s => s.Name)
                .IsRequired()
                .HasMaxLength(150);

            entity.HasOne(s => s.Company)
                .WithMany(c => c.Sites)
                .HasForeignKey(s => s.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(s => s.CompanyId);
        });

        // Worker configuration
        modelBuilder.Entity<Worker>(entity =>
        {
            entity.HasKey(w => w.Id);

            entity.Property(w => w.Name)
                .IsRequired();

            entity.Property(w => w.Role)
                .IsRequired();

            entity.HasOne(w => w.Site)
                .WithMany(s => s.Workers)
                .HasForeignKey(w => w.SiteId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(w => w.SiteId);
        });

        // Material configuration
        modelBuilder.Entity<Material>(entity =>
        {
            entity.HasKey(m => m.Id);

            entity.Property(m => m.Name)
                .IsRequired();

            entity.HasOne(m => m.Site)
                .WithMany(s => s.Materials)
                .HasForeignKey(m => m.SiteId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(m => m.SiteId);
        });

        // Equipment configuration
        modelBuilder.Entity<Equipment>(entity =>
        {
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Name)
                .IsRequired();

            entity.HasOne(e => e.Site)
                .WithMany(s => s.Equipment)
                .HasForeignKey(e => e.SiteId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(e => e.SiteId);
        });

        // Task configuration
        modelBuilder.Entity<WorkTask>(entity =>
        {
            entity.HasKey(t => t.Id);

            entity.Property(t => t.Title)
                .IsRequired();

            entity.Property(t => t.WorkerId)
                .IsRequired();

            entity.HasOne(t => t.Site)
                .WithMany(s => s.Tasks)
                .HasForeignKey(t => t.SiteId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(t => t.Worker)
                .WithMany(w => w.Tasks)
                .HasForeignKey(t => t.WorkerId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(t => t.SiteId);
            entity.HasIndex(t => t.WorkerId);
        });

        // Notification configuration
        modelBuilder.Entity<Notification>(entity =>
        {
            entity.HasKey(n => n.Id);

            entity.Property(n => n.Message)
                .IsRequired();

            entity.HasOne(n => n.Site)
                .WithMany(s => s.Notifications)
                .HasForeignKey(n => n.SiteId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(n => n.SiteId);
        });
    }
}
