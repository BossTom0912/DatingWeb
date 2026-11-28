using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.DatePlans;

namespace DatingWeb.Application.DatePlans;

public interface IDatePlanService
{
    Task<ApplicationResult<PagedResult<DatePlanSummaryResponse>>> ListAsync(
        Guid userId,
        DatePlanQuery query,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<DatePlanDetailResponse>> GetByIdAsync(
        Guid userId,
        Guid datePlanId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<DatePlanDetailResponse>> CreateAsync(
        Guid userId,
        CreateDatePlanRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<DatePlanDetailResponse>> UpdateAsync(
        Guid userId,
        Guid datePlanId,
        UpdateDatePlanRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<DatePlanDetailResponse>> TransitionStatusAsync(
        Guid userId,
        Guid datePlanId,
        TransitionDatePlanStatusRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<DatePlanActivityResponse>> AddActivityAsync(
        Guid userId,
        Guid datePlanId,
        CreateDatePlanActivityRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<DatePlanActivityResponse>> UpdateActivityAsync(
        Guid userId,
        Guid datePlanId,
        Guid activityId,
        UpdateDatePlanActivityRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<bool>> DeleteActivityAsync(
        Guid userId,
        Guid datePlanId,
        Guid activityId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<DatePlanChecklistItemResponse>> AddChecklistItemAsync(
        Guid userId,
        Guid datePlanId,
        CreateDatePlanChecklistItemRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<DatePlanChecklistItemResponse>> UpdateChecklistItemAsync(
        Guid userId,
        Guid datePlanId,
        Guid itemId,
        UpdateDatePlanChecklistItemRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<bool>> DeleteChecklistItemAsync(
        Guid userId,
        Guid datePlanId,
        Guid itemId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<DatePlanChecklistItemResponse>> CompleteChecklistItemAsync(
        Guid userId,
        Guid datePlanId,
        Guid itemId,
        CompleteDatePlanChecklistItemRequest? request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<IReadOnlyList<DatePlanDiaryNoteResponse>>> ListDiaryNotesAsync(
        Guid userId,
        Guid datePlanId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<DatePlanDiaryNoteResponse>> GetDiaryNoteByIdAsync(
        Guid userId,
        Guid datePlanId,
        Guid noteId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<DatePlanDiaryNoteResponse>> CreateDiaryNoteAsync(
        Guid userId,
        Guid datePlanId,
        CreateDatePlanDiaryNoteRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<DatePlanDiaryNoteResponse>> UpdateDiaryNoteAsync(
        Guid userId,
        Guid datePlanId,
        Guid noteId,
        UpdateDatePlanDiaryNoteRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<bool>> DeleteDiaryNoteAsync(
        Guid userId,
        Guid datePlanId,
        Guid noteId,
        CancellationToken cancellationToken = default);
}
