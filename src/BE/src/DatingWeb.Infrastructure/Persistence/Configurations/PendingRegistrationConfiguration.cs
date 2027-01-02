using DatingWeb.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DatingWeb.Infrastructure.Persistence.Configurations;

public sealed class PendingRegistrationConfiguration : IEntityTypeConfiguration<PendingRegistration>
{
    public void Configure(EntityTypeBuilder<PendingRegistration> builder)
    {
        builder.ToTable("PendingRegistrations", "app");

        builder.HasKey(registration => registration.Id)
            .HasName("PK_PendingRegistrations");

        builder.Property(registration => registration.Id)
            .ValueGeneratedOnAdd()
            .HasDefaultValueSql("NEWSEQUENTIALID()");

        builder.Property(registration => registration.Email).HasMaxLength(256).IsRequired();
        builder.Property(registration => registration.NormalizedEmail).HasMaxLength(256).IsRequired();
        builder.Property(registration => registration.UserName).HasMaxLength(100).IsRequired();
        builder.Property(registration => registration.NormalizedUserName).HasMaxLength(100).IsRequired();
        builder.Property(registration => registration.DisplayName).HasMaxLength(120).IsRequired();
        builder.Property(registration => registration.PasswordHash).HasMaxLength(500).IsRequired();
        builder.Property(registration => registration.CodeHash).HasMaxLength(500).IsRequired();
        builder.Property(registration => registration.ExpiresAt).HasColumnType("datetime2");
        builder.Property(registration => registration.LastCodeSentAt).HasColumnType("datetime2");
        builder.Property(registration => registration.FailedAttemptCount).HasDefaultValue(0);
        builder.Property(registration => registration.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(registration => registration.NormalizedEmail)
            .IsUnique()
            .HasDatabaseName("UX_PendingRegistrations_NormalizedEmail");

        builder.HasIndex(registration => registration.NormalizedUserName)
            .IsUnique()
            .HasDatabaseName("UX_PendingRegistrations_NormalizedUserName");
    }
}
