using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DatingWeb.Infrastructure.Persistence.Configurations;

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users", "app", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint("CK_Users_Status", "[Status] IN (1, 2, 3)");
        });

        builder.HasKey(user => user.Id)
            .HasName("PK_Users");

        builder.Property(user => user.Id)
            .ValueGeneratedOnAdd()
            .HasDefaultValueSql("NEWSEQUENTIALID()");

        builder.Property(user => user.Email)
            .HasMaxLength(256)
            .IsRequired();

        builder.Property(user => user.NormalizedEmail)
            .HasMaxLength(256)
            .IsRequired();

        builder.Property(user => user.UserName)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(user => user.NormalizedUserName)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(user => user.PasswordHash)
            .HasMaxLength(500)
            .IsRequired();

        builder.Property(user => user.SecurityStamp)
            .HasMaxLength(64)
            .IsRequired()
            .HasDefaultValueSql("REPLACE(CONVERT(NVARCHAR(36), NEWID()), N'-', N'')");

        builder.Property(user => user.PhoneNumber)
            .HasMaxLength(30);

        builder.Property(user => user.EmailConfirmed)
            .HasDefaultValue(false);

        builder.Property(user => user.Status)
            .HasConversion<byte>()
            .HasDefaultValue(UserStatus.Active)
            .HasSentinel((UserStatus)0);

        builder.Property(user => user.LastLoginAt)
            .HasColumnType("datetime2");

        builder.Property(user => user.LockReason)
            .HasMaxLength(500);

        builder.Property(user => user.LockedAt)
            .HasColumnType("datetime2");

        builder.Property(user => user.LockedByUserId);

        builder.Property(user => user.CreatedAt)
            .HasColumnType("datetime2")
            .HasDefaultValueSql("SYSUTCDATETIME()");

        builder.Property(user => user.UpdatedAt)
            .HasColumnType("datetime2");

        builder.Property(user => user.DeletedAt)
            .HasColumnType("datetime2");

        builder.Property(user => user.IsDeleted)
            .HasDefaultValue(false);

        builder.HasIndex(user => user.NormalizedEmail)
            .IsUnique()
            .HasFilter("[IsDeleted] = 0")
            .HasDatabaseName("UX_Users_NormalizedEmail");

        builder.HasIndex(user => user.NormalizedUserName)
            .IsUnique()
            .HasFilter("[IsDeleted] = 0")
            .HasDatabaseName("UX_Users_NormalizedUserName");

        builder.HasIndex(user => new { user.Status, user.CreatedAt })
            .IsDescending(false, true)
            .HasFilter("[IsDeleted] = 0")
            .HasDatabaseName("IX_Users_Status_CreatedAt");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(user => user.LockedByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Users_LockedBy");
    }
}
