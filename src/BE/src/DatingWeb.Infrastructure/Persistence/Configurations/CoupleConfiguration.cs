using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DatingWeb.Infrastructure.Persistence.Configurations;

public sealed class CoupleConfiguration : IEntityTypeConfiguration<Couple>
{
    public void Configure(EntityTypeBuilder<Couple> builder)
    {
        builder.ToTable("Couples", "app");

        builder.HasKey(couple => couple.Id)
            .HasName("PK_Couples");

        builder.Property(couple => couple.Id)
            .ValueGeneratedOnAdd()
            .HasDefaultValueSql("NEWSEQUENTIALID()");

        builder.Property(couple => couple.DisplayName)
            .HasMaxLength(150);

        builder.Property(couple => couple.RelationshipStartDate)
            .HasColumnType("date");

        builder.Property(couple => couple.Status)
            .HasConversion<byte>()
            .HasDefaultValue(CoupleStatus.Active)
            .HasSentinel((CoupleStatus)0);

        builder.Property(couple => couple.DisconnectedAt)
            .HasColumnType("datetime2");

        builder.Property(couple => couple.CreatedAt)
            .HasColumnType("datetime2")
            .HasDefaultValueSql("SYSUTCDATETIME()");

        builder.Property(couple => couple.UpdatedAt)
            .HasColumnType("datetime2");

        builder.Property(couple => couple.DeletedAt)
            .HasColumnType("datetime2");

        builder.Property(couple => couple.IsDeleted)
            .HasDefaultValue(false);

        builder.Property(couple => couple.RowVersion)
            .IsRowVersion()
            .IsConcurrencyToken();
    }
}
