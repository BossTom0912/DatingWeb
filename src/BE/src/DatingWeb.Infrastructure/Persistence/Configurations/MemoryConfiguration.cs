using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DatingWeb.Infrastructure.Persistence.Configurations;

public sealed class MemoryConfiguration : IEntityTypeConfiguration<Memory>
{
    public void Configure(EntityTypeBuilder<Memory> builder)
    {
        builder.ToTable("Memories", "app", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint(
                "CK_Memories_Coordinates",
                "CASE WHEN Latitude IS NULL AND Longitude IS NULL THEN 1 WHEN Latitude IS NOT NULL AND Longitude IS NOT NULL AND Latitude >= -90.000000 AND Latitude <= 90.000000 AND Longitude >= -180.000000 AND Longitude <= 180.000000 THEN 1 ELSE 0 END = 1");
            tableBuilder.HasCheckConstraint("CK_Memories_Status", "[Status] IN (1, 2, 3)");
        });

        builder.HasKey(memory => memory.Id)
            .HasName("PK_Memories");

        builder.Property(memory => memory.Id)
            .ValueGeneratedOnAdd()
            .HasDefaultValueSql("NEWSEQUENTIALID()");

        builder.Property(memory => memory.CoupleId)
            .IsRequired();

        builder.Property(memory => memory.Title)
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(memory => memory.LocationName)
            .HasMaxLength(250)
            .IsRequired(false);

        builder.Property(memory => memory.Latitude)
            .HasPrecision(9, 6);

        builder.Property(memory => memory.Longitude)
            .HasPrecision(9, 6);

        builder.Property(memory => memory.MemoryDate)
            .HasColumnType("date");

        builder.Property(memory => memory.Type)
            .HasConversion<byte>();

        builder.Property(memory => memory.Description)
            .HasMaxLength(2000);

        builder.Property(memory => memory.IsFavorite)
            .HasDefaultValue(false);

        builder.Property(memory => memory.Visibility)
            .HasConversion<byte>()
            .HasDefaultValue(MemoryVisibility.CoupleOnly)
            .HasSentinel((MemoryVisibility)0);

        builder.Property(memory => memory.Status)
            .HasConversion<byte>()
            .HasDefaultValue(MemoryStatus.Active)
            .HasSentinel((MemoryStatus)0);

        builder.Property(memory => memory.ModeratedByUserId);

        builder.Property(memory => memory.ModeratedAt)
            .HasColumnType("datetime2");

        builder.Property(memory => memory.ModerationReason)
            .HasMaxLength(500);

        builder.Property(memory => memory.CreatedByUserId)
            .IsRequired();

        builder.Property(memory => memory.UpdatedByUserId);

        builder.Property(memory => memory.CreatedAt)
            .HasColumnType("datetime2")
            .HasDefaultValueSql("SYSUTCDATETIME()");

        builder.Property(memory => memory.UpdatedAt)
            .HasColumnType("datetime2");

        builder.Property(memory => memory.DeletedAt)
            .HasColumnType("datetime2");

        builder.Property(memory => memory.IsDeleted)
            .HasDefaultValue(false);

        builder.HasOne<Couple>()
            .WithMany()
            .HasForeignKey(memory => memory.CoupleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Memories_Couples");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(memory => memory.CreatedByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Memories_CreatedBy");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(memory => memory.UpdatedByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Memories_UpdatedBy");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(memory => memory.ModeratedByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Memories_ModeratedBy");

        builder.HasIndex(memory => new { memory.CoupleId, memory.Type, memory.MemoryDate })
            .IsDescending(false, false, true)
            .HasFilter("[IsDeleted] = 0")
            .HasDatabaseName("IX_Memories_Couple_Type_Date");

        builder.HasIndex(memory => new { memory.CoupleId, memory.IsFavorite })
            .HasFilter("[IsDeleted] = 0")
            .HasDatabaseName("IX_Memories_Couple_Favorite");
    }
}
