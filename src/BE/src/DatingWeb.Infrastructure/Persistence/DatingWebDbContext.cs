using DatingWeb.Application.Common;
using DatingWeb.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DatingWeb.Infrastructure.Persistence;

public sealed class DatingWebDbContext : DbContext
{
    private static readonly ValueConverter<DateTime, DateTime> UtcDateTimeConverter = new(
        v => UtcDateTimeHelper.NormalizeUtc(v),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    private static readonly ValueConverter<DateTime?, DateTime?> NullableUtcDateTimeConverter = new(
        v => v.HasValue ? UtcDateTimeHelper.NormalizeUtc(v.Value) : null,
        v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : null);

    public DatingWebDbContext(DbContextOptions<DatingWebDbContext> options)
        : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<UploadedFile> Files => Set<UploadedFile>();
    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PendingRegistration> PendingRegistrations => Set<PendingRegistration>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<Couple> Couples => Set<Couple>();
    public DbSet<CoupleMember> CoupleMembers => Set<CoupleMember>();
    public DbSet<CoupleHeroSyncRequest> CoupleHeroSyncRequests => Set<CoupleHeroSyncRequest>();
    public DbSet<CoupleDisconnectionRequest> CoupleDisconnectionRequests => Set<CoupleDisconnectionRequest>();
    public DbSet<CoupleInvitation> CoupleInvitations => Set<CoupleInvitation>();
    public DbSet<CoupleSetting> CoupleSettings => Set<CoupleSetting>();
    public DbSet<MilestoneTemplate> MilestoneTemplates => Set<MilestoneTemplate>();
    public DbSet<CoupleMilestone> CoupleMilestones => Set<CoupleMilestone>();
    public DbSet<Memory> Memories => Set<Memory>();
    public DbSet<MemoryImage> MemoryImages => Set<MemoryImage>();
    public DbSet<MemoryTag> MemoryTags => Set<MemoryTag>();
    public DbSet<FoodCategory> FoodCategories => Set<FoodCategory>();
    public DbSet<FoodItem> FoodItems => Set<FoodItem>();
    public DbSet<FoodRouletteSpin> FoodRouletteSpins => Set<FoodRouletteSpin>();
    public DbSet<DatePlan> DatePlans => Set<DatePlan>();
    public DbSet<DatePlanLocation> DatePlanLocations => Set<DatePlanLocation>();
    public DbSet<DatePlanActivity> DatePlanActivities => Set<DatePlanActivity>();
    public DbSet<DatePlanChecklistItem> DatePlanChecklistItems => Set<DatePlanChecklistItem>();
    public DbSet<DatePlanDiaryNote> DatePlanDiaryNotes => Set<DatePlanDiaryNote>();
    public DbSet<PiggyBankGoal> PiggyBankGoals => Set<PiggyBankGoal>();
    public DbSet<PiggyBankTransaction> PiggyBankTransactions => Set<PiggyBankTransaction>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationSetting> NotificationSettings => Set<NotificationSetting>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<ReportNote> ReportNotes => Set<ReportNote>();
    public DbSet<SupportTicket> SupportTickets => Set<SupportTicket>();
    public DbSet<SupportTicketMessage> SupportTicketMessages => Set<SupportTicketMessage>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();
    public DbSet<LookupType> LookupTypes => Set<LookupType>();
    public DbSet<LookupValue> LookupValues => Set<LookupValue>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<UserSubscription> UserSubscriptions => Set<UserSubscription>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("app");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DatingWebDbContext).Assembly);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                if (property.GetValueConverter() is not null)
                {
                    continue;
                }

                if (property.ClrType == typeof(DateTime))
                {
                    property.SetValueConverter(UtcDateTimeConverter);
                }
                else if (property.ClrType == typeof(DateTime?))
                {
                    property.SetValueConverter(NullableUtcDateTimeConverter);
                }
            }
        }

        base.OnModelCreating(modelBuilder);
    }
}
