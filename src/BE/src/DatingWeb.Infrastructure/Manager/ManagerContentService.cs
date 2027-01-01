using System.Text.Json;
using DatingWeb.Application.Common;
using DatingWeb.Application.Manager;
using DatingWeb.Contracts.Manager;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Infrastructure.Reports;
using DatingWeb.Infrastructure.SupportTickets;
using Microsoft.EntityFrameworkCore;

namespace DatingWeb.Infrastructure.Manager;

public sealed class ManagerContentService : IManagerContentService
{
    private readonly DatingWebDbContext _dbContext;
    private readonly TimeProvider _timeProvider;
    private readonly IAuditWriter _auditWriter;
    private readonly ReportService _reportService;
    private readonly SupportTicketService _supportTicketService;
    private readonly IDbExceptionMapper _dbExceptionMapper;

    public ManagerContentService(
        DatingWebDbContext dbContext,
        TimeProvider timeProvider,
        IAuditWriter auditWriter,
        ReportService reportService,
        SupportTicketService supportTicketService,
        IDbExceptionMapper? dbExceptionMapper = null)
    {
        _dbContext = dbContext;
        _timeProvider = timeProvider;
        _auditWriter = auditWriter;
        _reportService = reportService;
        _supportTicketService = supportTicketService;
        _dbExceptionMapper = dbExceptionMapper ?? new DbExceptionMapper();
    }

    public async Task<ApplicationResult<ManagerDashboardResponse>> GetDashboardAsync(
        Guid managerUserId,
        CancellationToken cancellationToken = default)
    {
        var pendingReports = await _dbContext.Reports.AsNoTracking().CountAsync(r => r.Status == ReportStatus.Pending, cancellationToken);
        var reviewingReports = await _dbContext.Reports.AsNoTracking().CountAsync(r => r.Status == ReportStatus.Reviewing, cancellationToken);
        var unassignedReports = await _dbContext.Reports.AsNoTracking().CountAsync(
            r => r.AssignedManagerId == null && (r.Status == ReportStatus.Pending || r.Status == ReportStatus.Reviewing),
            cancellationToken);

        var openTickets = await _dbContext.SupportTickets.AsNoTracking().CountAsync(t => t.Status == SupportTicketStatus.Open, cancellationToken);
        var inProgressTickets = await _dbContext.SupportTickets.AsNoTracking().CountAsync(t => t.Status == SupportTicketStatus.InProgress, cancellationToken);
        var unassignedTickets = await _dbContext.SupportTickets.AsNoTracking().CountAsync(
            t => t.AssignedManagerId == null && (t.Status == SupportTicketStatus.Open || t.Status == SupportTicketStatus.InProgress),
            cancellationToken);
        var highPriorityOpen = await _dbContext.SupportTickets.AsNoTracking().CountAsync(
            t => t.Priority == SupportTicketPriority.High && (t.Status == SupportTicketStatus.Open || t.Status == SupportTicketStatus.InProgress),
            cancellationToken);

        var activeFoodCats = await _dbContext.FoodCategories.AsNoTracking().CountAsync(c => c.IsActive, cancellationToken);
        var activeMilestones = await _dbContext.MilestoneTemplates.AsNoTracking().CountAsync(m => m.IsActive, cancellationToken);

        var urgentReportEntities = await _dbContext.Reports
            .AsNoTracking()
            .Where(r => r.Status == ReportStatus.Pending || r.Status == ReportStatus.Reviewing)
            .OrderBy(r => r.AssignedManagerId == null ? 0 : 1)
            .ThenBy(r => r.CreatedAt)
            .Take(5)
            .ToListAsync(cancellationToken);

        var urgentTicketEntities = await _dbContext.SupportTickets
            .AsNoTracking()
            .Where(t => t.Status == SupportTicketStatus.Open || t.Status == SupportTicketStatus.InProgress)
            .OrderByDescending(t => t.Priority)
            .ThenBy(t => t.AssignedManagerId == null ? 0 : 1)
            .ThenBy(t => t.CreatedAt)
            .Take(5)
            .ToListAsync(cancellationToken);

        var urgentReports = await _reportService.MapManagerSummariesAsync(urgentReportEntities, cancellationToken);
        var urgentTickets = await _supportTicketService.MapSummariesAsync(urgentTicketEntities, cancellationToken);

        return ApplicationResult<ManagerDashboardResponse>.Success(
            new ManagerDashboardResponse(
                pendingReports,
                reviewingReports,
                unassignedReports,
                openTickets,
                inProgressTickets,
                unassignedTickets,
                highPriorityOpen,
                activeFoodCats,
                activeMilestones,
                urgentReports,
                urgentTickets));
    }

    public async Task<ApplicationResult<IReadOnlyList<ManagerFoodCategoryResponse>>> ListFoodCategoriesAsync(
        CancellationToken cancellationToken = default)
    {
        var categories = await _dbContext.FoodCategories
            .AsNoTracking()
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Name)
            .ThenBy(c => c.Code)
            .ToListAsync(cancellationToken);

        var refCounts = await _dbContext.FoodItems
            .AsNoTracking()
            .Where(fi => !fi.IsDeleted && fi.CategoryId != null)
            .GroupBy(fi => fi.CategoryId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

        var result = categories.Select(c =>
        {
            refCounts.TryGetValue(c.Id, out var count);
            return new ManagerFoodCategoryResponse(
                c.Id,
                c.Code,
                c.Name,
                c.IsActive,
                c.SortOrder,
                count,
                UtcDateTimeHelper.NormalizeUtc(c.CreatedAt),
                UtcDateTimeHelper.NormalizeUtc(c.UpdatedAt));
        }).ToArray();

        return ApplicationResult<IReadOnlyList<ManagerFoodCategoryResponse>>.Success(result);
    }

    public async Task<ApplicationResult<ManagerFoodCategoryResponse>> CreateFoodCategoryAsync(
        Guid managerUserId,
        CreateFoodCategoryRequest request,
        CancellationToken cancellationToken = default)
    {
        var code = request.Code?.Trim().ToUpperInvariant() ?? string.Empty;
        var name = request.Name?.Trim() ?? string.Empty;

        if (code.Length == 0 || code.Length > 50)
        {
            return ApplicationResult<ManagerFoodCategoryResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Category code must be between 1 and 50 characters.",
                "code");
        }

        if (name.Length == 0 || name.Length > 120)
        {
            return ApplicationResult<ManagerFoodCategoryResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Category name must be between 1 and 120 characters.",
                "name");
        }

        var duplicate = await _dbContext.FoodCategories
            .AsNoTracking()
            .AnyAsync(c => c.Code.ToUpper() == code, cancellationToken);

        if (duplicate)
        {
            return ApplicationResult<ManagerFoodCategoryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.TemplateCodeDuplicate,
                $"Food category with code '{code}' already exists.",
                "code");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var entity = FoodCategory.Create(code, name, request.IsActive, request.SortOrder, now);
        _dbContext.FoodCategories.Add(entity);

        _auditWriter.Stage(
            managerUserId,
            "Template.FoodCategory.Created",
            "FoodCategory",
            entity.Id,
            null,
            JsonSerializer.Serialize(new { entity.Code, entity.Name, entity.SortOrder, entity.IsActive }),
            eventId: Guid.NewGuid());

        var conflictFailure = await TrySaveChangesHandlingConflictAsync<ManagerFoodCategoryResponse>(
            $"Food category with code '{code}' already exists.",
            cancellationToken);
        if (conflictFailure is not null)
        {
            return conflictFailure;
        }

        return ApplicationResult<ManagerFoodCategoryResponse>.Success(
            new ManagerFoodCategoryResponse(
                entity.Id,
                entity.Code,
                entity.Name,
                entity.IsActive,
                entity.SortOrder,
                0,
                UtcDateTimeHelper.NormalizeUtc(entity.CreatedAt),
                UtcDateTimeHelper.NormalizeUtc(entity.UpdatedAt)),
            ApplicationResultStatus.Created);
    }

    public async Task<ApplicationResult<ManagerFoodCategoryResponse>> UpdateFoodCategoryAsync(
        Guid managerUserId,
        Guid categoryId,
        UpdateFoodCategoryRequest request,
        CancellationToken cancellationToken = default)
    {
        var code = request.Code?.Trim().ToUpperInvariant() ?? string.Empty;
        var name = request.Name?.Trim() ?? string.Empty;

        if (code.Length == 0 || code.Length > 50)
        {
            return ApplicationResult<ManagerFoodCategoryResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Category code must be between 1 and 50 characters.",
                "code");
        }

        if (name.Length == 0 || name.Length > 120)
        {
            return ApplicationResult<ManagerFoodCategoryResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Category name must be between 1 and 120 characters.",
                "name");
        }

        var entity = await _dbContext.FoodCategories
            .FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken);

        if (entity is null)
        {
            return ApplicationResult<ManagerFoodCategoryResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.FoodCategoryNotFound,
                "Food category was not found.");
        }

        var duplicate = await _dbContext.FoodCategories
            .AsNoTracking()
            .AnyAsync(c => c.Id != categoryId && c.Code.ToUpper() == code, cancellationToken);

        if (duplicate)
        {
            return ApplicationResult<ManagerFoodCategoryResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.TemplateCodeDuplicate,
                $"Food category with code '{code}' already exists.",
                "code");
        }

        var oldSnapshot = JsonSerializer.Serialize(new { entity.Code, entity.Name, entity.SortOrder, entity.IsActive });
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        entity.Update(code, name, request.IsActive, request.SortOrder, now);

        _auditWriter.Stage(
            managerUserId,
            "Template.FoodCategory.Updated",
            "FoodCategory",
            entity.Id,
            oldSnapshot,
            JsonSerializer.Serialize(new { entity.Code, entity.Name, entity.SortOrder, entity.IsActive }),
            eventId: Guid.NewGuid());

        var conflictFailure = await TrySaveChangesHandlingConflictAsync<ManagerFoodCategoryResponse>(
            $"Food category with code '{code}' already exists.",
            cancellationToken);
        if (conflictFailure is not null)
        {
            return conflictFailure;
        }

        var refCount = await _dbContext.FoodItems
            .AsNoTracking()
            .CountAsync(fi => !fi.IsDeleted && fi.CategoryId == entity.Id, cancellationToken);

        return ApplicationResult<ManagerFoodCategoryResponse>.Success(
            new ManagerFoodCategoryResponse(
                entity.Id,
                entity.Code,
                entity.Name,
                entity.IsActive,
                entity.SortOrder,
                refCount,
                UtcDateTimeHelper.NormalizeUtc(entity.CreatedAt),
                UtcDateTimeHelper.NormalizeUtc(entity.UpdatedAt)));
    }

    public async Task<ApplicationResult<IReadOnlyList<ManagerMilestoneTemplateResponse>>> ListMilestoneTemplatesAsync(
        CancellationToken cancellationToken = default)
    {
        var templates = await _dbContext.MilestoneTemplates
            .AsNoTracking()
            .OrderBy(t => t.DayNumber ?? (t.MonthNumber ?? 0) * 30)
            .ThenBy(t => t.Code)
            .ToListAsync(cancellationToken);

        var refCounts = await _dbContext.CoupleMilestones
            .AsNoTracking()
            .Where(cm => cm.TemplateId != null)
            .GroupBy(cm => cm.TemplateId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

        var result = templates.Select(t =>
        {
            refCounts.TryGetValue(t.Id, out var count);
            return new ManagerMilestoneTemplateResponse(
                t.Id,
                t.Code,
                t.Name,
                t.DayNumber,
                t.MonthNumber,
                t.IsActive,
                count,
                UtcDateTimeHelper.NormalizeUtc(t.CreatedAt));
        }).ToArray();

        return ApplicationResult<IReadOnlyList<ManagerMilestoneTemplateResponse>>.Success(result);
    }

    public async Task<ApplicationResult<ManagerMilestoneTemplateResponse>> CreateMilestoneTemplateAsync(
        Guid managerUserId,
        CreateMilestoneTemplateRequest request,
        CancellationToken cancellationToken = default)
    {
        var validationError = ValidateMilestoneInput(request.Code, request.Name, request.DayNumber, request.MonthNumber, out var code, out var name);
        if (validationError is not null)
        {
            return ApplicationResult<ManagerMilestoneTemplateResponse>.Failure(
                validationError.Code == ErrorCodes.MilestoneTemplateInvalidInterval
                    ? ApplicationResultStatus.UnprocessableEntity
                    : ApplicationResultStatus.ValidationError,
                validationError.Code,
                validationError.Message,
                validationError.Field);
        }

        var duplicate = await _dbContext.MilestoneTemplates
            .AsNoTracking()
            .AnyAsync(t => t.Code.ToUpper() == code, cancellationToken);

        if (duplicate)
        {
            return ApplicationResult<ManagerMilestoneTemplateResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.TemplateCodeDuplicate,
                $"Milestone template with code '{code}' already exists.",
                "code");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var entity = MilestoneTemplate.Create(code, name, request.DayNumber, request.MonthNumber, request.IsActive, now);
        _dbContext.MilestoneTemplates.Add(entity);

        _auditWriter.Stage(
            managerUserId,
            "Template.Milestone.Created",
            "MilestoneTemplate",
            entity.Id,
            null,
            JsonSerializer.Serialize(new { entity.Code, entity.Name, entity.DayNumber, entity.MonthNumber, entity.IsActive }),
            eventId: Guid.NewGuid());

        var conflictFailure = await TrySaveChangesHandlingConflictAsync<ManagerMilestoneTemplateResponse>(
            $"Milestone template with code '{code}' already exists.",
            cancellationToken);
        if (conflictFailure is not null)
        {
            return conflictFailure;
        }

        return ApplicationResult<ManagerMilestoneTemplateResponse>.Success(
            new ManagerMilestoneTemplateResponse(
                entity.Id,
                entity.Code,
                entity.Name,
                entity.DayNumber,
                entity.MonthNumber,
                entity.IsActive,
                0,
                UtcDateTimeHelper.NormalizeUtc(entity.CreatedAt)),
            ApplicationResultStatus.Created);
    }

    public async Task<ApplicationResult<ManagerMilestoneTemplateResponse>> UpdateMilestoneTemplateAsync(
        Guid managerUserId,
        Guid templateId,
        UpdateMilestoneTemplateRequest request,
        CancellationToken cancellationToken = default)
    {
        var validationError = ValidateMilestoneInput(request.Code, request.Name, request.DayNumber, request.MonthNumber, out var code, out var name);
        if (validationError is not null)
        {
            return ApplicationResult<ManagerMilestoneTemplateResponse>.Failure(
                validationError.Code == ErrorCodes.MilestoneTemplateInvalidInterval
                    ? ApplicationResultStatus.UnprocessableEntity
                    : ApplicationResultStatus.ValidationError,
                validationError.Code,
                validationError.Message,
                validationError.Field);
        }

        var entity = await _dbContext.MilestoneTemplates
            .FirstOrDefaultAsync(t => t.Id == templateId, cancellationToken);

        if (entity is null)
        {
            return ApplicationResult<ManagerMilestoneTemplateResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.MilestoneTemplateNotFound,
                "Milestone template was not found.");
        }

        var duplicate = await _dbContext.MilestoneTemplates
            .AsNoTracking()
            .AnyAsync(t => t.Id != templateId && t.Code.ToUpper() == code, cancellationToken);

        if (duplicate)
        {
            return ApplicationResult<ManagerMilestoneTemplateResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.TemplateCodeDuplicate,
                $"Milestone template with code '{code}' already exists.",
                "code");
        }

        var oldSnapshot = JsonSerializer.Serialize(new { entity.Code, entity.Name, entity.DayNumber, entity.MonthNumber, entity.IsActive });
        entity.Update(code, name, request.DayNumber, request.MonthNumber, request.IsActive);

        _auditWriter.Stage(
            managerUserId,
            "Template.Milestone.Updated",
            "MilestoneTemplate",
            entity.Id,
            oldSnapshot,
            JsonSerializer.Serialize(new { entity.Code, entity.Name, entity.DayNumber, entity.MonthNumber, entity.IsActive }),
            eventId: Guid.NewGuid());

        var conflictFailure = await TrySaveChangesHandlingConflictAsync<ManagerMilestoneTemplateResponse>(
            $"Milestone template with code '{code}' already exists.",
            cancellationToken);
        if (conflictFailure is not null)
        {
            return conflictFailure;
        }

        var refCount = await _dbContext.CoupleMilestones
            .AsNoTracking()
            .CountAsync(cm => cm.TemplateId == entity.Id, cancellationToken);

        return ApplicationResult<ManagerMilestoneTemplateResponse>.Success(
            new ManagerMilestoneTemplateResponse(
                entity.Id,
                entity.Code,
                entity.Name,
                entity.DayNumber,
                entity.MonthNumber,
                entity.IsActive,
                refCount,
                UtcDateTimeHelper.NormalizeUtc(entity.CreatedAt)));
    }

    private async Task<ApplicationResult<T>?> TrySaveChangesHandlingConflictAsync<T>(
        string duplicateMessage,
        CancellationToken cancellationToken)
    {
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApplicationResult<T>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CommonConflict,
                "The resource was updated by another user. Please refresh and try again.");
        }
        catch (DbUpdateException ex) when (_dbExceptionMapper.GetStatusCode(ex) == ApplicationResultStatus.Conflict)
        {
            return ApplicationResult<T>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.TemplateCodeDuplicate,
                duplicateMessage,
                "code");
        }
    }

    private static ApplicationError? ValidateMilestoneInput(
        string? rawCode,
        string? rawName,
        int? dayNumber,
        int? monthNumber,
        out string code,
        out string name)
    {
        code = rawCode?.Trim().ToUpperInvariant() ?? string.Empty;
        name = rawName?.Trim() ?? string.Empty;

        if (code.Length == 0 || code.Length > 50)
        {
            return new ApplicationError(
                ErrorCodes.ValidationInvalidFormat,
                "Template code must be between 1 and 50 characters.",
                "code");
        }

        if (name.Length == 0 || name.Length > 150)
        {
            return new ApplicationError(
                ErrorCodes.ValidationInvalidFormat,
                "Template name must be between 1 and 150 characters.",
                "name");
        }

        if (dayNumber.HasValue == monthNumber.HasValue)
        {
            return new ApplicationError(
                ErrorCodes.MilestoneTemplateInvalidInterval,
                "Exactly one of DayNumber or MonthNumber must be provided.",
                "dayNumber");
        }

        if (dayNumber is <= 0 or > 36500)
        {
            return new ApplicationError(
                ErrorCodes.ValidationOutOfRange,
                "DayNumber must be between 1 and 36500.",
                "dayNumber");
        }

        if (monthNumber is <= 0 or > 1200)
        {
            return new ApplicationError(
                ErrorCodes.ValidationOutOfRange,
                "MonthNumber must be between 1 and 1200.",
                "monthNumber");
        }

        return null;
    }
}
