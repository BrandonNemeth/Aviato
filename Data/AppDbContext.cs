using System;
using Microsoft.EntityFrameworkCore;
using Aviato.Data.Models;

namespace Aviato.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        public DbSet<SongRecord> SongRecords { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<SongRecord>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.UserName).IsRequired().HasMaxLength(200);
                entity.Property(e => e.SongName).IsRequired().HasMaxLength(300);
                entity.Property(e => e.Artists).IsRequired().HasMaxLength(500);
                entity.Property(e => e.SpotifyUrl).HasMaxLength(1000).IsRequired(false);
                entity.Property(e => e.RetrievedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.Property(e => e.UserNotes).HasMaxLength(2000).IsRequired(false);
            });
        }
    }
}
