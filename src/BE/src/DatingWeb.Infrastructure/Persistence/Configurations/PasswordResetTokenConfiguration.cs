using DatingWeb.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DatingWeb.Infrastructure.Persistence.Configurations;

public sealed class PasswordResetTokenConfiguration : IEntityTypeConfiguration<PasswordResetToken>
{
    public void Configure(EntityTypeBuilder<PasswordResetToken> builder)
    {
        builder.ToTable("PasswordResetTokens", "app");

        builder.HasKey(token => token.Id)
            .HasName("PK_PasswordResetTokens");

        builder.Property(token => token.Id)
            .ValueGeneratedOnAdd()
            .HasDefaultValueSql("NEWSEQUENTIALID()");

        builder.Property(token => token.UserId).IsRequired();
        builder.Property(token => token.NormalizedEmail).HasMaxLength(256).IsRequired();
        builder.Property(token => token.CodeHash).HasMaxLength(500).IsRequired();
        builder.Property(token => token.ExpiresAt).HasColumnType("datetime2");
        builder.Property(token => token.LastCodeSentAt).HasColumnType("datetime2");
        builder.Property(token => token.FailedAttemptCount).HasDefaultValue(0);
        builder.Property(token => token.UsedAt).HasColumnType("datetime2");
        builder.Property(token => token.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(token => token.UserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PasswordResetTokens_Users");

        builder.HasIndex(token => new { token.NormalizedEmail, token.UsedAt, token.ExpiresAt })
            .HasDatabaseName("IX_PasswordResetTokens_NormalizedEmail_UsedAt_ExpiresAt");

        builder.HasIndex(token => new { token.UserId, token.UsedAt })
            .HasDatabaseName("IX_PasswordResetTokens_UserId_UsedAt");
    }
}
