using DatingWeb.Application.Common;
using DatingWeb.Contracts.Manager;

namespace DatingWeb.Application.Manager;

public interface IManagerContentService
{
    Task<ApplicationResult<ManagerDashboardResponse>> GetDashboardAsync(
        Guid managerUserId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<IReadOnlyList<ManagerFoodCategoryResponse>>> ListFoodCategoriesAsync(
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<ManagerFoodCategoryResponse>> CreateFoodCategoryAsync(
        Guid managerUserId,
        CreateFoodCategoryRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<ManagerFoodCategoryResponse>> UpdateFoodCategoryAsync(
        Guid managerUserId,
        Guid categoryId,
        UpdateFoodCategoryRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<IReadOnlyList<ManagerMilestoneTemplateResponse>>> ListMilestoneTemplatesAsync(
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<ManagerMilestoneTemplateResponse>> CreateMilestoneTemplateAsync(
        Guid managerUserId,
        CreateMilestoneTemplateRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<ManagerMilestoneTemplateResponse>> UpdateMilestoneTemplateAsync(
        Guid managerUserId,
        Guid templateId,
        UpdateMilestoneTemplateRequest request,
        CancellationToken cancellationToken = default);
}
