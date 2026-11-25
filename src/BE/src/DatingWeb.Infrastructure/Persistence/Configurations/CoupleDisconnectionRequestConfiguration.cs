using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DatingWeb.Infrastructure.Persistence.Configurations;

public sealed class CoupleDisconnectionRequestConfiguration : IEntityTypeConfiguration<CoupleDisconnectionRequest>
{
    public void Configure(EntityTypeBuilder<CoupleDisconnectionRequest> builder)
    {
        builder.ToTable("CoupleDisconnectionRequests", "app", t =>
        {
            t.HasCheckConstraint(
                "CK_CoupleDisconnectionRequests_IsOpen",
                "([IsOpen] = 1 AND [Status] IN (1, 3, 4)) OR ([IsOpen] = 0 AND [Status] NOT IN (1, 3, 4))");
        });
        builder.ConfigureSequentialGuidKey("PK_CoupleDisconnectionRequests");

        builder.Property(request => request.RequestReason).HasMaxLength(1000).IsRequired();
        builder.Property(request => request.PartnerReason).HasMaxLength(1000);
        builder.Property(request => request.AdminDecisionReason).HasMaxLength(1000);
        builder.Property(request => request.Status)
            .HasConversion<byte>()
            .HasDefaultValue(CoupleDisconnectionRequestStatus.PendingPartnerApproval)
            .HasSentinel((CoupleDisconnectionRequestStatus)0);
        builder.Property(request => request.IsOpen)
            .IsRequired()
            .HasDefaultValue(false);
        builder.Property(request => request.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(request => request.RespondedAt).HasColumnType("datetime2");
        builder.Property(request => request.AdminReviewedAt).HasColumnType("datetime2");
        builder.Property(request => request.PartnerDeadlineAt).HasColumnType("datetime2");
        builder.Property(request => request.ExpiresAt).HasColumnType("datetime2");
        builder.Property(request => request.RowVersion).IsRowVersion().IsConcurrencyToken();

        builder.HasIndex(request => request.CoupleId)
            .HasFilter("[IsOpen] = 1")
            .IsUnique()
            .HasDatabaseName("UX_CoupleDisconnectionRequests_Couple_IsOpen");
        builder.HasIndex(request => new { request.CoupleId, request.CreatedAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_CoupleDisconnectionRequests_Couple_CreatedAt");

        builder.HasOne<Couple>().WithMany().HasForeignKey(request => request.CoupleId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_CoupleDisconnectionRequests_Couples");
        builder.HasOne<User>().WithMany().HasForeignKey(request => request.RequestedByUserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_CoupleDisconnectionRequests_Requester");
        builder.HasOne<User>().WithMany().HasForeignKey(request => request.RespondedByUserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_CoupleDisconnectionRequests_Responder");
        builder.HasOne<User>().WithMany().HasForeignKey(request => request.AdminReviewedByUserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_CoupleDisconnectionRequests_AdminReviewer");
    }
}
