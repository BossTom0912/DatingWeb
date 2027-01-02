using DatingWeb.Domain.Common;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DatingWeb.Infrastructure.Persistence.Configurations;

internal static class SchemaConfigurationHelpers
{
    public static void ConfigureSequentialGuidKey<TEntity>(
        this EntityTypeBuilder<TEntity> builder,
        string primaryKeyName)
        where TEntity : Entity
    {
        builder.HasKey(entity => entity.Id)
            .HasName(primaryKeyName);

        builder.Property(entity => entity.Id)
            .ValueGeneratedOnAdd()
            .HasDefaultValueSql("NEWSEQUENTIALID()");
    }
}

public sealed class UploadedFileConfiguration : IEntityTypeConfiguration<UploadedFile>
{
    public void Configure(EntityTypeBuilder<UploadedFile> builder)
    {
        builder.ToTable("Files", "app");
        builder.ConfigureSequentialGuidKey("PK_Files");

        builder.Property(file => file.OriginalFileName).HasMaxLength(255).IsRequired();
        builder.Property(file => file.StoredFileName).HasMaxLength(255).IsRequired();
        builder.Property(file => file.ContentType).HasMaxLength(100).IsRequired();
        builder.Property(file => file.StorageProvider).HasMaxLength(50).IsRequired();
        builder.Property(file => file.StoragePath).HasMaxLength(1000).IsRequired();
        builder.Property(file => file.PublicUrl).HasMaxLength(1000);
        builder.Property(file => file.Purpose).HasColumnType("tinyint").HasDefaultValue((byte)1);
        builder.Property(file => file.Sha256Hash).HasMaxLength(64);
        builder.Property(file => file.OriginCoupleId);
        builder.Property(file => file.BoundCoupleId);
        builder.Property(file => file.BoundEntityId);
        builder.Property(file => file.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(file => file.DeletedAt).HasColumnType("datetime2");
        builder.Property(file => file.IsDeleted).HasDefaultValue(false);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(file => file.OwnerUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Files_OwnerUser");

        builder.HasOne<Couple>()
            .WithMany()
            .HasForeignKey(file => file.OriginCoupleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Files_OriginCouple");

        builder.HasOne<Couple>()
            .WithMany()
            .HasForeignKey(file => file.BoundCoupleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Files_BoundCouple");
    }
}

public sealed class UserProfileConfiguration : IEntityTypeConfiguration<UserProfile>
{
    public void Configure(EntityTypeBuilder<UserProfile> builder)
    {
        builder.ToTable("UserProfiles", "app");
        builder.ConfigureSequentialGuidKey("PK_UserProfiles");

        builder.Property(profile => profile.DisplayName).HasMaxLength(120).IsRequired();
        builder.Property(profile => profile.Bio).HasMaxLength(500);
        builder.Property(profile => profile.BirthDate).HasColumnType("date");
        builder.Property(profile => profile.AuraId).HasMaxLength(30).IsRequired();
        builder.Property(profile => profile.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(profile => profile.UpdatedAt).HasColumnType("datetime2");

        builder.HasIndex(profile => profile.UserId)
            .IsUnique()
            .HasDatabaseName("UX_UserProfiles_UserId");

        builder.HasIndex(profile => profile.AuraId)
            .IsUnique()
            .HasDatabaseName("UX_UserProfiles_AuraId");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(profile => profile.UserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_UserProfiles_Users");

        builder.HasOne<UploadedFile>()
            .WithMany()
            .HasForeignKey(profile => profile.AvatarFileId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_UserProfiles_AvatarFile");
    }
}

public sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("Roles", "app");
        builder.ConfigureSequentialGuidKey("PK_Roles");

        builder.Property(role => role.Code).HasMaxLength(50).IsRequired();
        builder.Property(role => role.Name).HasMaxLength(100).IsRequired();
        builder.Property(role => role.Description).HasMaxLength(300);
        builder.Property(role => role.IsSystemRole).HasDefaultValue(true).HasSentinel(true);
        builder.Property(role => role.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(role => role.UpdatedAt).HasColumnType("datetime2");

        builder.HasIndex(role => role.Code)
            .IsUnique()
            .HasDatabaseName("UX_Roles_Code");
    }
}

public sealed class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    public void Configure(EntityTypeBuilder<Permission> builder)
    {
        builder.ToTable("Permissions", "app");
        builder.ConfigureSequentialGuidKey("PK_Permissions");

        builder.Property(permission => permission.Code).HasMaxLength(100).IsRequired();
        builder.Property(permission => permission.Name).HasMaxLength(150).IsRequired();
        builder.Property(permission => permission.GroupName).HasMaxLength(100).IsRequired();
        builder.Property(permission => permission.Description).HasMaxLength(300);
        builder.Property(permission => permission.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(permission => permission.Code)
            .IsUnique()
            .HasDatabaseName("UX_Permissions_Code");
    }
}

public sealed class UserRoleConfiguration : IEntityTypeConfiguration<UserRole>
{
    public void Configure(EntityTypeBuilder<UserRole> builder)
    {
        builder.ToTable("UserRoles", "app");

        builder.HasKey(userRole => new { userRole.UserId, userRole.RoleId })
            .HasName("PK_UserRoles");

        builder.Property(userRole => userRole.AssignedAt)
            .HasColumnType("datetime2")
            .HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(userRole => userRole.UserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_UserRoles_Users");

        builder.HasOne<Role>()
            .WithMany()
            .HasForeignKey(userRole => userRole.RoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_UserRoles_Roles");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(userRole => userRole.AssignedByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_UserRoles_AssignedBy");
    }
}

public sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.ToTable("RolePermissions", "app");

        builder.HasKey(rolePermission => new { rolePermission.RoleId, rolePermission.PermissionId })
            .HasName("PK_RolePermissions");

        builder.HasOne<Role>()
            .WithMany()
            .HasForeignKey(rolePermission => rolePermission.RoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_RolePermissions_Roles");

        builder.HasOne<Permission>()
            .WithMany()
            .HasForeignKey(rolePermission => rolePermission.PermissionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_RolePermissions_Permissions");
    }
}

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("RefreshTokens", "app");
        builder.ConfigureSequentialGuidKey("PK_RefreshTokens");

        builder.Property(token => token.TokenHash).HasMaxLength(500).IsRequired();
        builder.Property(token => token.ExpiresAt).HasColumnType("datetime2");
        builder.Property(token => token.RevokedAt).HasColumnType("datetime2");
        builder.Property(token => token.RevokedReason).HasMaxLength(100);
        builder.Property(token => token.DeviceInfo).HasMaxLength(300);
        builder.Property(token => token.IpAddress).HasMaxLength(64);
        builder.Property(token => token.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(token => token.UserId).HasDatabaseName("IX_RefreshTokens_UserId");
        builder.HasIndex(token => token.ExpiresAt).HasDatabaseName("IX_RefreshTokens_ExpiresAt");
        builder.HasIndex(token => token.TokenHash)
            .IsUnique()
            .HasDatabaseName("UX_RefreshTokens_TokenHash");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(token => token.UserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_RefreshTokens_Users");
    }
}

public sealed class CoupleMemberConfiguration : IEntityTypeConfiguration<CoupleMember>
{
    public void Configure(EntityTypeBuilder<CoupleMember> builder)
    {
        builder.ToTable("CoupleMembers", "app");
        builder.ConfigureSequentialGuidKey("PK_CoupleMembers");

        builder.Property(member => member.MemberRole)
            .HasConversion<byte>()
            .HasDefaultValue(CoupleMemberRole.Partner)
            .HasSentinel((CoupleMemberRole)0);

        builder.Property(member => member.Status)
            .HasConversion<byte>()
            .HasDefaultValue(CoupleMemberStatus.Active)
            .HasSentinel((CoupleMemberStatus)0);

        builder.Property(member => member.Nickname).HasMaxLength(120);
        builder.Property(member => member.HeroBackgroundFileId);
        builder.Property(member => member.JoinedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(member => member.LeftAt).HasColumnType("datetime2");

        builder.HasOne<UploadedFile>()
            .WithMany()
            .HasForeignKey(member => member.HeroBackgroundFileId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CoupleMembers_HeroBackgroundFile");

        builder.HasIndex(member => new { member.CoupleId, member.UserId })
            .IsUnique()
            .HasDatabaseName("UX_CoupleMembers_Couple_User");

        builder.HasIndex(member => member.UserId)
            .IsUnique()
            .HasFilter("[Status] = 1")
            .HasDatabaseName("UX_CoupleMembers_User_Active");

        builder.HasIndex(member => new { member.UserId, member.Status })
            .HasDatabaseName("IX_CoupleMembers_User_Status");

        builder.HasOne<Couple>()
            .WithMany()
            .HasForeignKey(member => member.CoupleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CoupleMembers_Couples");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(member => member.UserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CoupleMembers_Users");
    }
}

public sealed class CoupleInvitationConfiguration : IEntityTypeConfiguration<CoupleInvitation>
{
    public void Configure(EntityTypeBuilder<CoupleInvitation> builder)
    {
        builder.ToTable("CoupleInvitations", "app");
        builder.ConfigureSequentialGuidKey("PK_CoupleInvitations");

        builder.Property(invitation => invitation.ReceiverAuraId).HasMaxLength(30).IsRequired();
        builder.Property(invitation => invitation.Message).HasMaxLength(CoupleInvitation.MaxMessageLength);
        builder.Property(invitation => invitation.Status)
            .HasConversion<byte>()
            .HasDefaultValue(CoupleInvitationStatus.Pending)
            .HasSentinel((CoupleInvitationStatus)0);
        builder.Property(invitation => invitation.ExpiresAt).HasColumnType("datetime2");
        builder.Property(invitation => invitation.RespondedAt).HasColumnType("datetime2");
        builder.Property(invitation => invitation.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(invitation => invitation.RowVersion).IsRowVersion().IsConcurrencyToken();

        builder.HasIndex(invitation => new { invitation.SenderUserId, invitation.ReceiverAuraId })
            .IsUnique()
            .HasFilter("[Status] = 1")
            .HasDatabaseName("UX_CoupleInvitations_Sender_ReceiverAura_Pending");

        builder.HasIndex(invitation => invitation.SenderUserId).HasDatabaseName("IX_CoupleInvitations_Sender");
        builder.HasIndex(invitation => invitation.ReceiverUserId).HasDatabaseName("IX_CoupleInvitations_Receiver");
        builder.HasIndex(invitation => new { invitation.ReceiverAuraId, invitation.Status }).HasDatabaseName("IX_CoupleInvitations_ReceiverAura_Status");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(invitation => invitation.SenderUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CoupleInvitations_Sender");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(invitation => invitation.ReceiverUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CoupleInvitations_Receiver");
    }
}

public sealed class CoupleSettingConfiguration : IEntityTypeConfiguration<CoupleSetting>
{
    public void Configure(EntityTypeBuilder<CoupleSetting> builder)
    {
        builder.ToTable("CoupleSettings", "app");
        builder.ConfigureSequentialGuidKey("PK_CoupleSettings");

        builder.Property(setting => setting.AllowPartnerEditMemory).HasDefaultValue(true).HasSentinel(true);
        builder.Property(setting => setting.AllowPartnerEditDatePlan).HasDefaultValue(true).HasSentinel(true);
        builder.Property(setting => setting.PrivacyLevel)
            .HasConversion<byte>()
            .HasDefaultValue(CouplePrivacyLevel.CoupleOnly)
            .HasSentinel((CouplePrivacyLevel)0);
        builder.Property(setting => setting.UpdatedAt).HasColumnType("datetime2");

        builder.HasIndex(setting => setting.CoupleId)
            .IsUnique()
            .HasDatabaseName("UX_CoupleSettings_CoupleId");

        builder.HasOne<Couple>()
            .WithMany()
            .HasForeignKey(setting => setting.CoupleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CoupleSettings_Couples");
    }
}

public sealed class MilestoneTemplateConfiguration : IEntityTypeConfiguration<MilestoneTemplate>
{
    public void Configure(EntityTypeBuilder<MilestoneTemplate> builder)
    {
        builder.ToTable("MilestoneTemplates", "app");
        builder.ConfigureSequentialGuidKey("PK_MilestoneTemplates");

        builder.Property(template => template.Code).HasMaxLength(50).IsRequired();
        builder.Property(template => template.Name).HasMaxLength(150).IsRequired();
        builder.Property(template => template.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(template => template.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(template => template.Code)
            .IsUnique()
            .HasDatabaseName("UX_MilestoneTemplates_Code");
    }
}

public sealed class CoupleMilestoneConfiguration : IEntityTypeConfiguration<CoupleMilestone>
{
    public void Configure(EntityTypeBuilder<CoupleMilestone> builder)
    {
        builder.ToTable("CoupleMilestones", "app");
        builder.ConfigureSequentialGuidKey("PK_CoupleMilestones");

        builder.Property(milestone => milestone.Title).HasMaxLength(150).IsRequired();
        builder.Property(milestone => milestone.TargetDate).HasColumnType("date");
        builder.Property(milestone => milestone.CompletedAt).HasColumnType("datetime2");
        builder.Property(milestone => milestone.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(milestone => new { milestone.CoupleId, milestone.TargetDate })
            .HasDatabaseName("IX_CoupleMilestones_Couple_TargetDate");

        builder.HasOne<Couple>()
            .WithMany()
            .HasForeignKey(milestone => milestone.CoupleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CoupleMilestones_Couples");

        builder.HasOne<MilestoneTemplate>()
            .WithMany()
            .HasForeignKey(milestone => milestone.TemplateId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CoupleMilestones_Template");
    }
}

public sealed class MemoryImageConfiguration : IEntityTypeConfiguration<MemoryImage>
{
    public void Configure(EntityTypeBuilder<MemoryImage> builder)
    {
        builder.ToTable("MemoryImages", "app");
        builder.ConfigureSequentialGuidKey("PK_MemoryImages");

        builder.Property(image => image.SortOrder).HasDefaultValue(0);
        builder.Property(image => image.Caption).HasMaxLength(300);
        builder.Property(image => image.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(image => image.MemoryId).HasDatabaseName("IX_MemoryImages_MemoryId");
        builder.HasIndex(image => image.FileId).IsUnique().HasDatabaseName("UX_MemoryImages_FileId");

        builder.HasOne<Memory>()
            .WithMany()
            .HasForeignKey(image => image.MemoryId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_MemoryImages_Memories");

        builder.HasOne<UploadedFile>()
            .WithMany()
            .HasForeignKey(image => image.FileId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_MemoryImages_Files");
    }
}

public sealed class MemoryTagConfiguration : IEntityTypeConfiguration<MemoryTag>
{
    public void Configure(EntityTypeBuilder<MemoryTag> builder)
    {
        builder.ToTable("MemoryTags", "app");
        builder.ConfigureSequentialGuidKey("PK_MemoryTags");

        builder.Property(tag => tag.Name).HasMaxLength(80).IsRequired();
        builder.HasIndex(tag => tag.MemoryId).HasDatabaseName("IX_MemoryTags_MemoryId");

        builder.HasOne<Memory>()
            .WithMany()
            .HasForeignKey(tag => tag.MemoryId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_MemoryTags_Memories");
    }
}

public sealed class FoodCategoryConfiguration : IEntityTypeConfiguration<FoodCategory>
{
    public void Configure(EntityTypeBuilder<FoodCategory> builder)
    {
        builder.ToTable("FoodCategories", "app");
        builder.ConfigureSequentialGuidKey("PK_FoodCategories");

        builder.Property(category => category.Code).HasMaxLength(50).IsRequired();
        builder.Property(category => category.Name).HasMaxLength(120).IsRequired();
        builder.Property(category => category.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(category => category.SortOrder).HasDefaultValue(0);
        builder.Property(category => category.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(category => category.UpdatedAt).HasColumnType("datetime2");

        builder.HasIndex(category => category.Code)
            .IsUnique()
            .HasDatabaseName("UX_FoodCategories_Code");
    }
}

public sealed class FoodItemConfiguration : IEntityTypeConfiguration<FoodItem>
{
    public void Configure(EntityTypeBuilder<FoodItem> builder)
    {
        builder.ToTable("FoodItems", "app");
        builder.ConfigureSequentialGuidKey("PK_FoodItems");

        builder.Property(item => item.Name).HasMaxLength(150).IsRequired();
        builder.Property<string?>("NormalizedName")
            .HasMaxLength(150)
            .HasComputedColumnSql(
                "CONVERT(NVARCHAR(150), LOWER(TRIM((NCHAR(9)+NCHAR(10)+NCHAR(11)+NCHAR(12)+NCHAR(13)+NCHAR(32)+NCHAR(133)+NCHAR(160)+NCHAR(5760)+NCHAR(8192)+NCHAR(8193)+NCHAR(8194)+NCHAR(8195)+NCHAR(8196)+NCHAR(8197)+NCHAR(8198)+NCHAR(8199)+NCHAR(8200)+NCHAR(8201)+NCHAR(8202)+NCHAR(8232)+NCHAR(8233)+NCHAR(8239)+NCHAR(8287)+NCHAR(12288)) COLLATE Latin1_General_100_BIN2 FROM [Name] COLLATE Latin1_General_100_BIN2) COLLATE DATABASE_DEFAULT))",
                stored: true);
        builder.Property(item => item.Color).HasMaxLength(20);
        builder.Property(item => item.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(item => item.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(item => item.UpdatedAt).HasColumnType("datetime2");
        builder.Property(item => item.IsDeleted).HasDefaultValue(false);

        builder.HasIndex(item => item.CoupleId)
            .HasFilter("[IsDeleted] = 0")
            .HasDatabaseName("IX_FoodItems_Couple");

        builder.HasIndex("CoupleId", "NormalizedName")
            .IsUnique()
            .HasFilter("[IsDeleted] = 0")
            .HasDatabaseName("UX_FoodItems_Couple_Name");

        builder.HasOne<Couple>()
            .WithMany()
            .HasForeignKey(item => item.CoupleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_FoodItems_Couples");

        builder.HasOne<FoodCategory>()
            .WithMany()
            .HasForeignKey(item => item.CategoryId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_FoodItems_Category");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(item => item.CreatedByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_FoodItems_CreatedBy");
    }
}

public sealed class FoodRouletteSpinConfiguration : IEntityTypeConfiguration<FoodRouletteSpin>
{
    public void Configure(EntityTypeBuilder<FoodRouletteSpin> builder)
    {
        builder.ToTable("FoodRouletteSpins", "app");
        builder.ConfigureSequentialGuidKey("PK_FoodRouletteSpins");

        builder.Property(spin => spin.SelectedFoodItemNameSnapshot).HasMaxLength(150).IsRequired();
        builder.Property(spin => spin.ResultAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(spin => spin.Note).HasMaxLength(500);

        builder.HasIndex(spin => new { spin.CoupleId, spin.ResultAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_FoodRouletteSpins_Couple_ResultAt");

        builder.HasOne<Couple>()
            .WithMany()
            .HasForeignKey(spin => spin.CoupleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_FoodRouletteSpins_Couples");

        builder.HasOne<FoodItem>()
            .WithMany()
            .HasForeignKey(spin => spin.SelectedFoodItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_FoodRouletteSpins_FoodItems");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(spin => spin.SpunByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_FoodRouletteSpins_SpunBy");
    }
}

public sealed class DatePlanConfiguration : IEntityTypeConfiguration<DatePlan>
{
    public void Configure(EntityTypeBuilder<DatePlan> builder)
    {
        builder.ToTable("DatePlans", "app", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint(
                "CK_DatePlans_Budget",
                "CASE WHEN BudgetAmount IS NULL AND CurrencyCode IS NULL THEN 1 WHEN BudgetAmount IS NOT NULL AND CurrencyCode IS NOT NULL AND BudgetAmount > 0 AND LEN(TRIM(CurrencyCode)) = 3 AND CurrencyCode COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z][A-Z]' THEN 1 ELSE 0 END = 1");
        });
        builder.ConfigureSequentialGuidKey("PK_DatePlans");

        builder.Property(plan => plan.Title).HasMaxLength(200).IsRequired();
        builder.Property(plan => plan.Description).HasMaxLength(2000);
        builder.Property(plan => plan.PlannedAt).HasColumnType("datetime2");
        builder.Property(plan => plan.LocationName).HasMaxLength(250);
        builder.Property(plan => plan.BudgetAmount).HasColumnType("decimal(18,2)");
        builder.Property(plan => plan.CurrencyCode).HasMaxLength(3).HasColumnType("nvarchar(3)");
        builder.Property(plan => plan.Status)
            .HasConversion<byte>()
            .HasDefaultValue(DatePlanStatus.Draft)
            .HasSentinel((DatePlanStatus)0);
        builder.Property(plan => plan.ProgressPercent).HasDefaultValue((byte)0);
        builder.Property(plan => plan.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(plan => plan.UpdatedAt).HasColumnType("datetime2");
        builder.Property(plan => plan.CancelledAt).HasColumnType("datetime2");
        builder.Property(plan => plan.DeletedAt).HasColumnType("datetime2");
        builder.Property(plan => plan.IsDeleted).HasDefaultValue(false);

        builder.HasIndex(plan => new { plan.CoupleId, plan.PlannedAt })
            .IsDescending(false, true)
            .HasFilter("[IsDeleted] = 0")
            .HasDatabaseName("IX_DatePlans_Couple_PlannedAt");

        builder.HasIndex(plan => plan.CoverFileId)
            .IsUnique()
            .HasFilter("[CoverFileId] IS NOT NULL")
            .HasDatabaseName("UX_DatePlans_CoverFileId");

        builder.HasOne<Couple>()
            .WithMany()
            .HasForeignKey(plan => plan.CoupleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DatePlans_Couples");

        builder.HasOne<UploadedFile>()
            .WithMany()
            .HasForeignKey(plan => plan.CoverFileId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DatePlans_CoverFile");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(plan => plan.CreatedByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DatePlans_CreatedBy");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(plan => plan.UpdatedByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DatePlans_UpdatedBy");
    }
}

public sealed class DatePlanActivityConfiguration : IEntityTypeConfiguration<DatePlanActivity>
{
    public void Configure(EntityTypeBuilder<DatePlanActivity> builder)
    {
        builder.ToTable("DatePlanActivities", "app", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint(
                "CK_DatePlanActivities_TimeRange",
                "EndTime IS NULL OR EndTime >= StartTime");
        });
        builder.ConfigureSequentialGuidKey("PK_DatePlanActivities");

        builder.Property(activity => activity.StartTime).HasColumnType("time");
        builder.Property(activity => activity.EndTime).HasColumnType("time");
        builder.Property(activity => activity.Title).HasMaxLength(180).IsRequired();
        builder.Property(activity => activity.Description).HasMaxLength(1000);
        builder.Property(activity => activity.LocationName).HasMaxLength(250);
        builder.Property(activity => activity.SortOrder).HasDefaultValue(0);

        builder.HasIndex(activity => new { activity.DatePlanId, activity.SortOrder })
            .HasDatabaseName("IX_DatePlanActivities_DatePlan");

        builder.HasOne<DatePlan>()
            .WithMany()
            .HasForeignKey(activity => activity.DatePlanId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DatePlanActivities_DatePlans");
    }
}

public sealed class DatePlanChecklistItemConfiguration : IEntityTypeConfiguration<DatePlanChecklistItem>
{
    public void Configure(EntityTypeBuilder<DatePlanChecklistItem> builder)
    {
        builder.ToTable("DatePlanChecklistItems", "app");
        builder.ConfigureSequentialGuidKey("PK_DatePlanChecklistItems");

        builder.Property(item => item.Text).HasMaxLength(300).IsRequired();
        builder.Property(item => item.IsCompleted).HasDefaultValue(false);
        builder.Property(item => item.CompletedAt).HasColumnType("datetime2");
        builder.Property(item => item.SortOrder).HasDefaultValue(0);

        builder.HasIndex(item => new { item.DatePlanId, item.SortOrder })
            .HasDatabaseName("IX_DatePlanChecklistItems_DatePlan");

        builder.HasOne<DatePlan>()
            .WithMany()
            .HasForeignKey(item => item.DatePlanId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DatePlanChecklistItems_DatePlans");
    }
}

public sealed class DatePlanDiaryNoteConfiguration : IEntityTypeConfiguration<DatePlanDiaryNote>
{
    public void Configure(EntityTypeBuilder<DatePlanDiaryNote> builder)
    {
        builder.ToTable("DatePlanDiaryNotes", "app", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint("CK_DatePlanDiaryNotes_Status", "Status IN (1, 2)");
        });
        builder.ConfigureSequentialGuidKey("PK_DatePlanDiaryNotes");

        builder.Property(note => note.Mood).HasMaxLength(30);
        builder.Property(note => note.Content).HasMaxLength(3000).IsRequired();
        builder.Property(note => note.Visibility)
            .HasConversion<byte>()
            .HasDefaultValue(DiaryVisibility.CoupleOnly)
            .HasSentinel((DiaryVisibility)0);
        builder.Property(note => note.Status)
            .HasConversion<byte>()
            .HasDefaultValue(DiaryNoteStatus.Active)
            .HasSentinel((DiaryNoteStatus)0);
        builder.Property(note => note.ModeratedByUserId);
        builder.Property(note => note.ModeratedAt).HasColumnType("datetime2");
        builder.Property(note => note.ModerationReason).HasMaxLength(500);
        builder.Property(note => note.WrittenAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(note => note.UpdatedAt).HasColumnType("datetime2");
        builder.Property(note => note.DeletedAt).HasColumnType("datetime2");
        builder.Property(note => note.IsDeleted).HasDefaultValue(false);

        builder.HasIndex(note => note.DatePlanId).HasDatabaseName("IX_DatePlanDiaryNotes_DatePlan");

        builder.HasIndex(note => note.DatePlanId)
            .HasFilter("[IsDeleted] = 0")
            .HasDatabaseName("IX_DatePlanDiaryNotes_DatePlan_Active");

        builder.HasOne<DatePlan>()
            .WithMany()
            .HasForeignKey(note => note.DatePlanId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DatePlanDiaryNotes_DatePlans");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(note => note.UserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DatePlanDiaryNotes_Users");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(note => note.ModeratedByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DatePlanDiaryNotes_ModeratedBy");
    }
}

public sealed class PiggyBankGoalConfiguration : IEntityTypeConfiguration<PiggyBankGoal>
{
    public void Configure(EntityTypeBuilder<PiggyBankGoal> builder)
    {
        builder.ToTable("PiggyBankGoals", "app", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint("CK_PiggyBankGoals_TargetAmount", "TargetAmount > 0");
            tableBuilder.HasCheckConstraint("CK_PiggyBankGoals_CurrentAmount", "CurrentAmount >= 0");
            tableBuilder.HasCheckConstraint(
                "CK_PiggyBankGoals_CurrencyCode",
                "LEN(TRIM(CurrencyCode)) = 3 AND CurrencyCode COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z][A-Z]'");
            tableBuilder.HasCheckConstraint("CK_PiggyBankGoals_Status", "Status IN (1, 2, 3)");
        });
        builder.ConfigureSequentialGuidKey("PK_PiggyBankGoals");

        builder.Property(goal => goal.Name).HasMaxLength(PiggyBankGoal.MaxNameLength).IsRequired();
        builder.Property(goal => goal.TargetAmount).HasColumnType("decimal(18,2)");
        builder.Property(goal => goal.CurrentAmount).HasColumnType("decimal(18,2)").HasDefaultValue(0m);
        builder.Property(goal => goal.CurrencyCode).HasColumnType("char(3)").HasMaxLength(3).IsFixedLength().HasDefaultValue("VND");
        builder.Property(goal => goal.TargetDate).HasColumnType("date");
        builder.Property(goal => goal.DatePlanId);
        builder.Property(goal => goal.Status)
            .HasConversion<byte>()
            .HasDefaultValue(PiggyBankGoalStatus.Active)
            .HasSentinel((PiggyBankGoalStatus)0);
        builder.Property(goal => goal.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(goal => goal.UpdatedAt).HasColumnType("datetime2");
        builder.Property(goal => goal.IsDeleted).HasDefaultValue(false);
        builder.Property(goal => goal.RowVersion).IsRowVersion().IsConcurrencyToken();

        builder.HasIndex(goal => goal.CoupleId)
            .HasFilter("[IsDeleted] = 0")
            .HasDatabaseName("IX_PiggyBankGoals_Couple");

        builder.HasIndex(goal => goal.DatePlanId)
            .IsUnique()
            .HasFilter("[DatePlanId] IS NOT NULL AND [IsDeleted] = 0 AND [Status] <> 3")
            .HasDatabaseName("UX_PiggyBankGoals_DatePlanId");

        builder.HasOne<Couple>()
            .WithMany()
            .HasForeignKey(goal => goal.CoupleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PiggyBankGoals_Couples");

        builder.HasOne<DatePlan>()
            .WithMany()
            .HasForeignKey(goal => goal.DatePlanId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PiggyBankGoals_DatePlans");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(goal => goal.CreatedByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PiggyBankGoals_CreatedBy");
    }
}

public sealed class PiggyBankTransactionConfiguration : IEntityTypeConfiguration<PiggyBankTransaction>
{
    public void Configure(EntityTypeBuilder<PiggyBankTransaction> builder)
    {
        builder.ToTable("PiggyBankTransactions", "app", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint("CK_PiggyBankTransactions_Amount", "Amount > 0");
            tableBuilder.HasCheckConstraint("CK_PiggyBankTransactions_Type", "Type IN (1, 2, 3)");
            tableBuilder.HasCheckConstraint(
                "CK_PiggyBankTransactions_Adjustment",
                "CASE WHEN Type = 3 THEN CASE WHEN AdjustmentDirection IN (1, 2) AND Note IS NOT NULL AND DATALENGTH(TRIM((NCHAR(9)+NCHAR(10)+NCHAR(11)+NCHAR(12)+NCHAR(13)+NCHAR(32)+NCHAR(133)+NCHAR(160)+NCHAR(5760)+NCHAR(8192)+NCHAR(8193)+NCHAR(8194)+NCHAR(8195)+NCHAR(8196)+NCHAR(8197)+NCHAR(8198)+NCHAR(8199)+NCHAR(8200)+NCHAR(8201)+NCHAR(8202)+NCHAR(8232)+NCHAR(8233)+NCHAR(8239)+NCHAR(8287)+NCHAR(12288)) COLLATE Latin1_General_100_BIN2 FROM [Note] COLLATE Latin1_General_100_BIN2)) > 0 THEN 1 ELSE 0 END ELSE CASE WHEN AdjustmentDirection IS NULL THEN 1 ELSE 0 END END = 1");
        });
        builder.ConfigureSequentialGuidKey("PK_PiggyBankTransactions");

        builder.Property(transaction => transaction.Amount).HasColumnType("decimal(18,2)");
        builder.Property(transaction => transaction.Type).HasConversion<byte>();
        builder.Property(transaction => transaction.AdjustmentDirection).HasConversion<byte?>().HasColumnType("tinyint");
        builder.Property(transaction => transaction.Note).HasMaxLength(500);
        builder.Property(transaction => transaction.TransactionDate).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(transaction => transaction.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(transaction => new { transaction.GoalId, transaction.TransactionDate })
            .IsDescending(false, true)
            .HasDatabaseName("IX_PiggyBankTransactions_Goal_Date");

        builder.HasOne<PiggyBankGoal>()
            .WithMany()
            .HasForeignKey(transaction => transaction.GoalId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PiggyBankTransactions_Goals");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(transaction => transaction.UserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PiggyBankTransactions_Users");
    }
}

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications", "app");
        builder.ConfigureSequentialGuidKey("PK_Notifications");

        builder.Property(notification => notification.Title).HasMaxLength(200).IsRequired();
        builder.Property(notification => notification.Message).HasMaxLength(1000).IsRequired();
        builder.Property(notification => notification.DataJson).HasColumnType("nvarchar(max)");
        builder.Property(notification => notification.EventId).HasColumnType("uniqueidentifier");
        builder.Property(notification => notification.ReadAt).HasColumnType("datetime2");
        builder.Property(notification => notification.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(notification => new { notification.UserId, notification.CreatedAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_Notifications_User_CreatedAt");

        builder.HasIndex(notification => new { notification.EventId, notification.UserId })
            .IsUnique()
            .HasFilter("[EventId] IS NOT NULL")
            .HasDatabaseName("UX_Notifications_Event_Recipient");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(notification => notification.UserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Notifications_Users");
    }
}

public sealed class NotificationSettingConfiguration : IEntityTypeConfiguration<NotificationSetting>
{
    public void Configure(EntityTypeBuilder<NotificationSetting> builder)
    {
        builder.ToTable("NotificationSettings", "app");
        builder.ConfigureSequentialGuidKey("PK_NotificationSettings");

        builder.Property(setting => setting.EnableCoupleInvitations).HasDefaultValue(true).HasSentinel(true);
        builder.Property(setting => setting.EnableCoupleDisconnection).HasDefaultValue(true).HasSentinel(true);
        builder.Property(setting => setting.EnableAnniversaryReminder).HasDefaultValue(true).HasSentinel(true);
        builder.Property(setting => setting.EnableDatePlanReminder).HasDefaultValue(true).HasSentinel(true);
        builder.Property(setting => setting.EnablePiggyBankReminder).HasDefaultValue(true).HasSentinel(true);
        builder.Property(setting => setting.ReminderTime).HasColumnType("time");
        builder.Property(setting => setting.UpdatedAt).HasColumnType("datetime2");

        builder.HasIndex(setting => setting.UserId)
            .IsUnique()
            .HasDatabaseName("UX_NotificationSettings_UserId");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(setting => setting.UserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_NotificationSettings_Users");
    }
}

public sealed class ReportConfiguration : IEntityTypeConfiguration<Report>
{
    public void Configure(EntityTypeBuilder<Report> builder)
    {
        builder.ToTable("Reports", "app", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint("CK_Reports_Status", "Status IN (1, 2, 3, 4)");
            tableBuilder.HasCheckConstraint("CK_Reports_TargetType", "TargetType IN (1, 2, 3, 99)");
        });
        builder.ConfigureSequentialGuidKey("PK_Reports");

        builder.Property(report => report.TargetType).HasConversion<byte>();
        builder.Property(report => report.ReasonCode).HasMaxLength(80).IsRequired();
        builder.Property(report => report.Description).HasMaxLength(1000);
        builder.Property(report => report.Status)
            .HasConversion<byte>()
            .HasDefaultValue(ReportStatus.Pending)
            .HasSentinel((ReportStatus)0);
        builder.Property(report => report.ResolutionNote).HasMaxLength(1000);
        builder.Property(report => report.ResolvedByUserId);
        builder.Property(report => report.ResolvedAt).HasColumnType("datetime2");
        builder.Property(report => report.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(report => report.UpdatedAt).HasColumnType("datetime2");
        builder.Property(report => report.RowVersion).IsRowVersion().IsConcurrencyToken();

        builder.HasIndex(report => new { report.Status, report.CreatedAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_Reports_Status_CreatedAt");

        builder.HasIndex(report => new { report.ReporterUserId, report.CreatedAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_Reports_Reporter_CreatedAt");

        builder.HasIndex(report => new { report.AssignedManagerId, report.Status, report.CreatedAt })
            .IsDescending(false, false, true)
            .HasDatabaseName("IX_Reports_AssignedManager_Status");

        builder.HasIndex(report => new { report.TargetType, report.TargetId })
            .HasDatabaseName("IX_Reports_Target");

        builder.HasIndex(report => new { report.ReporterUserId, report.TargetType, report.TargetId })
            .IsUnique()
            .HasFilter("[Status] IN (1, 2)")
            .HasDatabaseName("UX_Reports_OpenTargetPerReporter");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(report => report.ReporterUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Reports_Reporter");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(report => report.AssignedManagerId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Reports_AssignedManager");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(report => report.ResolvedByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Reports_ResolvedBy");
    }
}

public sealed class ReportNoteConfiguration : IEntityTypeConfiguration<ReportNote>
{
    public void Configure(EntityTypeBuilder<ReportNote> builder)
    {
        builder.ToTable("ReportNotes", "app");
        builder.ConfigureSequentialGuidKey("PK_ReportNotes");

        builder.Property(note => note.Note).HasMaxLength(1000).IsRequired();
        builder.Property(note => note.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(note => note.ReportId).HasDatabaseName("IX_ReportNotes_ReportId");

        builder.HasOne<Report>()
            .WithMany()
            .HasForeignKey(note => note.ReportId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ReportNotes_Reports");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(note => note.ManagerUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ReportNotes_Manager");
    }
}

public sealed class SupportTicketConfiguration : IEntityTypeConfiguration<SupportTicket>
{
    public void Configure(EntityTypeBuilder<SupportTicket> builder)
    {
        builder.ToTable("SupportTickets", "app", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint("CK_SupportTickets_Status", "Status IN (1, 2, 3, 4)");
            tableBuilder.HasCheckConstraint("CK_SupportTickets_Priority", "Priority IN (1, 2, 3)");
        });
        builder.ConfigureSequentialGuidKey("PK_SupportTickets");

        builder.Property(ticket => ticket.Subject).HasMaxLength(200).IsRequired();
        builder.Property(ticket => ticket.Status)
            .HasConversion<byte>()
            .HasDefaultValue(SupportTicketStatus.Open)
            .HasSentinel((SupportTicketStatus)0);
        builder.Property(ticket => ticket.Priority)
            .HasConversion<byte>()
            .HasDefaultValue(SupportTicketPriority.Normal)
            .HasSentinel((SupportTicketPriority)0);
        builder.Property(ticket => ticket.ResolvedAt).HasColumnType("datetime2");
        builder.Property(ticket => ticket.ClosedAt).HasColumnType("datetime2");
        builder.Property(ticket => ticket.ClosedByUserId);
        builder.Property(ticket => ticket.LastRepliedAt).HasColumnType("datetime2");
        builder.Property(ticket => ticket.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(ticket => ticket.UpdatedAt).HasColumnType("datetime2");
        builder.Property(ticket => ticket.RowVersion).IsRowVersion().IsConcurrencyToken();

        builder.HasIndex(ticket => new { ticket.Status, ticket.CreatedAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_SupportTickets_Status_CreatedAt");

        builder.HasIndex(ticket => new { ticket.UserId, ticket.CreatedAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_SupportTickets_User_CreatedAt");

        builder.HasIndex(ticket => new { ticket.AssignedManagerId, ticket.Status, ticket.Priority, ticket.CreatedAt })
            .IsDescending(false, false, true, true)
            .HasDatabaseName("IX_SupportTickets_AssignedManager_Status");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(ticket => ticket.UserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SupportTickets_Users");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(ticket => ticket.AssignedManagerId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SupportTickets_AssignedManager");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(ticket => ticket.ClosedByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SupportTickets_ClosedBy");
    }
}

public sealed class SupportTicketMessageConfiguration : IEntityTypeConfiguration<SupportTicketMessage>
{
    public void Configure(EntityTypeBuilder<SupportTicketMessage> builder)
    {
        builder.ToTable("SupportTicketMessages", "app");
        builder.ConfigureSequentialGuidKey("PK_SupportTicketMessages");

        builder.Property(message => message.Message).HasMaxLength(3000).IsRequired();
        builder.Property(message => message.AttachmentFileId);
        builder.Property(message => message.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(message => new { message.TicketId, message.CreatedAt })
            .HasDatabaseName("IX_SupportTicketMessages_Ticket_CreatedAt");

        builder.HasIndex(message => message.AttachmentFileId)
            .IsUnique()
            .HasFilter("[AttachmentFileId] IS NOT NULL")
            .HasDatabaseName("UX_SupportTicketMessages_AttachmentFileId");

        builder.HasOne<SupportTicket>()
            .WithMany()
            .HasForeignKey(message => message.TicketId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SupportTicketMessages_Tickets");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(message => message.SenderUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SupportTicketMessages_Sender");

        builder.HasOne<UploadedFile>()
            .WithMany()
            .HasForeignKey(message => message.AttachmentFileId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SupportTicketMessages_AttachmentFile");
    }
}

public sealed class AppSettingConfiguration : IEntityTypeConfiguration<AppSetting>
{
    public void Configure(EntityTypeBuilder<AppSetting> builder)
    {
        builder.ToTable("AppSettings", "app");
        builder.ConfigureSequentialGuidKey("PK_AppSettings");

        builder.Property(setting => setting.Key).HasColumnName("Key").HasMaxLength(150).IsRequired();
        builder.Property(setting => setting.Value).HasColumnName("Value").HasMaxLength(2000).IsRequired();
        builder.Property(setting => setting.ValueType).HasMaxLength(50).IsRequired();
        builder.Property(setting => setting.GroupName).HasMaxLength(100).IsRequired();
        builder.Property(setting => setting.Description).HasMaxLength(500);
        builder.Property(setting => setting.IsSensitive).HasDefaultValue(false);
        builder.Property(setting => setting.UpdatedAt).HasColumnType("datetime2");
        builder.Property(setting => setting.UpdatedByUserId);

        builder.HasIndex(setting => setting.Key)
            .IsUnique()
            .HasDatabaseName("UX_AppSettings_Key");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(setting => setting.UpdatedByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AppSettings_UpdatedBy");
    }
}

public sealed class LookupTypeConfiguration : IEntityTypeConfiguration<LookupType>
{
    public void Configure(EntityTypeBuilder<LookupType> builder)
    {
        builder.ToTable("LookupTypes", "app");
        builder.ConfigureSequentialGuidKey("PK_LookupTypes");

        builder.Property(type => type.Code).HasMaxLength(80).IsRequired();
        builder.Property(type => type.Name).HasMaxLength(150).IsRequired();

        builder.HasIndex(type => type.Code)
            .IsUnique()
            .HasDatabaseName("UX_LookupTypes_Code");
    }
}

public sealed class LookupValueConfiguration : IEntityTypeConfiguration<LookupValue>
{
    public void Configure(EntityTypeBuilder<LookupValue> builder)
    {
        builder.ToTable("LookupValues", "app");
        builder.ConfigureSequentialGuidKey("PK_LookupValues");

        builder.Property(value => value.Code).HasMaxLength(80).IsRequired();
        builder.Property(value => value.Name).HasMaxLength(150).IsRequired();
        builder.Property(value => value.SortOrder).HasDefaultValue(0);
        builder.Property(value => value.IsActive).HasDefaultValue(true).HasSentinel(true);

        builder.HasIndex(value => new { value.LookupTypeId, value.Code })
            .IsUnique()
            .HasDatabaseName("UX_LookupValues_Type_Code");

        builder.HasOne<LookupType>()
            .WithMany()
            .HasForeignKey(value => value.LookupTypeId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_LookupValues_LookupTypes");
    }
}

public sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs", "app");
        builder.ConfigureSequentialGuidKey("PK_AuditLogs");

        builder.Property(log => log.Action).HasMaxLength(150).IsRequired();
        builder.Property(log => log.EntityName).HasMaxLength(150).IsRequired();
        builder.Property(log => log.OldValueJson).HasColumnType("nvarchar(max)");
        builder.Property(log => log.NewValueJson).HasColumnType("nvarchar(max)");
        builder.Property(log => log.EventId).HasColumnType("uniqueidentifier");
        builder.Property(log => log.CorrelationId).HasColumnType("uniqueidentifier");
        builder.Property(log => log.RequestPath).HasMaxLength(500);
        builder.Property(log => log.HttpMethod).HasMaxLength(10);
        builder.Property(log => log.IpAddress).HasMaxLength(64);
        builder.Property(log => log.UserAgent).HasMaxLength(500);
        builder.Property(log => log.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(log => log.CreatedAt)
            .IsDescending()
            .HasDatabaseName("IX_AuditLogs_CreatedAt");

        builder.HasIndex(log => new { log.EntityName, log.EntityId })
            .HasDatabaseName("IX_AuditLogs_Entity");

        builder.HasIndex(log => new { log.ActorUserId, log.CreatedAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_AuditLogs_Actor_CreatedAt");

        builder.HasIndex(log => new { log.Action, log.CreatedAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_AuditLogs_Action_CreatedAt");

        builder.HasIndex(log => log.EventId)
            .HasFilter("[EventId] IS NOT NULL")
            .HasDatabaseName("IX_AuditLogs_EventId");

        builder.HasIndex(log => log.CorrelationId)
            .HasFilter("[CorrelationId] IS NOT NULL")
            .HasDatabaseName("IX_AuditLogs_CorrelationId");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(log => log.ActorUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AuditLogs_Actor");
    }
}

public sealed class PlanConfiguration : IEntityTypeConfiguration<Plan>
{
    public void Configure(EntityTypeBuilder<Plan> builder)
    {
        builder.ToTable("Plans", "app");
        builder.ConfigureSequentialGuidKey("PK_Plans");

        builder.Property(plan => plan.Code).HasMaxLength(50).IsRequired();
        builder.Property(plan => plan.Name).HasMaxLength(120).IsRequired();
        builder.Property(plan => plan.Price).HasColumnType("decimal(18,2)");
        builder.Property(plan => plan.BillingCycle).HasConversion<byte>();
        builder.Property(plan => plan.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(plan => plan.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(plan => plan.Code)
            .IsUnique()
            .HasDatabaseName("UX_Plans_Code");
    }
}

public sealed class UserSubscriptionConfiguration : IEntityTypeConfiguration<UserSubscription>
{
    public void Configure(EntityTypeBuilder<UserSubscription> builder)
    {
        builder.ToTable("UserSubscriptions", "app");
        builder.ConfigureSequentialGuidKey("PK_UserSubscriptions");

        builder.Property(subscription => subscription.Status).HasConversion<byte>();
        builder.Property(subscription => subscription.StartedAt).HasColumnType("datetime2");
        builder.Property(subscription => subscription.ExpiresAt).HasColumnType("datetime2");
        builder.Property(subscription => subscription.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasIndex(subscription => new { subscription.UserId, subscription.Status })
            .HasDatabaseName("IX_UserSubscriptions_User_Status");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(subscription => subscription.UserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_UserSubscriptions_Users");

        builder.HasOne<Plan>()
            .WithMany()
            .HasForeignKey(subscription => subscription.PlanId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_UserSubscriptions_Plans");
    }
}

public sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("IdempotencyRecords", "app");
        builder.ConfigureSequentialGuidKey("PK_IdempotencyRecords");

        builder.Property(record => record.KeyScope).HasMaxLength(450).IsRequired();
        builder.Property(record => record.OperationName).HasMaxLength(100).IsRequired();
        builder.Property(record => record.ResourceId).HasMaxLength(100);
        builder.Property(record => record.RequestPayloadHash).HasMaxLength(64).IsRequired();
        builder.Property(record => record.ResponseBodyJson).HasColumnType("nvarchar(max)").IsRequired();
        builder.Property(record => record.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(record => record.ExpiresAt).HasColumnType("datetime2");

        builder.HasIndex(record => record.KeyScope)
            .IsUnique()
            .HasDatabaseName("UX_IdempotencyRecords_KeyScope");

        builder.HasIndex(record => record.CreatedAt)
            .IsDescending()
            .HasDatabaseName("IX_IdempotencyRecords_CreatedAt");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(record => record.ActorUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_IdempotencyRecords_Users");
    }
}

public sealed class CoupleHeroSyncRequestConfiguration : IEntityTypeConfiguration<CoupleHeroSyncRequest>
{
    public void Configure(EntityTypeBuilder<CoupleHeroSyncRequest> builder)
    {
        builder.ToTable("CoupleHeroSyncRequests", "app");
        builder.ConfigureSequentialGuidKey("PK_CoupleHeroSyncRequests");

        builder.Property(r => r.Status)
            .HasConversion<byte>()
            .HasDefaultValue(CoupleHeroSyncRequestStatus.Pending)
            .HasSentinel((CoupleHeroSyncRequestStatus)0);
        builder.Property(r => r.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(r => r.RespondedAt).HasColumnType("datetime2");

        builder.HasIndex(r => r.CoupleId)
            .IsUnique()
            .HasFilter("[Status] = 1")
            .HasDatabaseName("UX_CoupleHeroSyncRequests_Couple_Pending");

        builder.HasIndex(r => new { r.TargetUserId, r.Status, r.CreatedAt })
            .IsDescending(false, false, true)
            .HasDatabaseName("IX_CoupleHeroSyncRequests_Target_Status");

        builder.HasOne<Couple>()
            .WithMany()
            .HasForeignKey(r => r.CoupleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CoupleHeroSyncRequests_Couples");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(r => r.ProposedByUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CoupleHeroSyncRequests_ProposedBy");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(r => r.TargetUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CoupleHeroSyncRequests_TargetUser");

        builder.HasOne<UploadedFile>()
            .WithMany()
            .HasForeignKey(r => r.FileId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CoupleHeroSyncRequests_Files");
    }
}

public sealed class DatePlanLocationConfiguration : IEntityTypeConfiguration<DatePlanLocation>
{
    public void Configure(EntityTypeBuilder<DatePlanLocation> builder)
    {
        builder.ToTable("DatePlanLocations", "app");
        builder.ConfigureSequentialGuidKey("PK_DatePlanLocations");

        builder.Property(loc => loc.Name).HasMaxLength(250).IsRequired();
        builder.Property(loc => loc.SortOrder).HasDefaultValue(0);

        builder.HasIndex(loc => new { loc.DatePlanId, loc.SortOrder })
            .HasDatabaseName("IX_DatePlanLocations_DatePlan");

        builder.HasOne<DatePlan>()
            .WithMany()
            .HasForeignKey(loc => loc.DatePlanId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DatePlanLocations_DatePlans");
    }
}
