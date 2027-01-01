using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PickleballBooking.Web.Domain;

namespace PickleballBooking.Web.Data;

public sealed class BookingDbContext(DbContextOptions<BookingDbContext> options)
    : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<Court> Courts => Set<Court>();

    public DbSet<Booking> Bookings => Set<Booking>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.UseOpenIddict();

        modelBuilder.Entity<Court>(court =>
        {
            court.HasKey(x => x.Id);
            court.Property(x => x.Name).HasMaxLength(50).IsRequired();
            court.HasIndex(x => x.Number).IsUnique();
        });

        modelBuilder.Entity<Booking>(booking =>
        {
            booking.HasKey(x => x.Id);
            booking.Property(x => x.StartUtc).IsRequired();
            booking.Property(x => x.UserId).HasMaxLength(450).IsRequired();

            booking.HasOne<Booking>()
                .WithMany()
                .HasForeignKey(x => x.ParentBookingId)
                .OnDelete(DeleteBehavior.Restrict);

            booking.HasOne(x => x.Court)
                .WithMany()
                .HasForeignKey(x => x.CourtId)
                .OnDelete(DeleteBehavior.Restrict);

            booking.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            booking.HasIndex(x => new { x.CourtId, x.StartUtc })
                .IsUnique()
                .HasFilter("[CancelledUtc] IS NULL");

            booking.HasIndex(x => new { x.UserId, x.StartUtc })
                .HasFilter("[CancelledUtc] IS NULL");
        });

        modelBuilder.Entity<Court>().HasData(
            new Court { Id = 1, Number = 1, Name = "Court 1" },
            new Court { Id = 2, Number = 2, Name = "Court 2" },
            new Court { Id = 3, Number = 3, Name = "Court 3" });
    }
}
