using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Reports;
using DatingWeb.Domain.Entities;

namespace DatingWeb.Application.Reports;

public interface IReportService
{
    Task<ApplicationResult<UserReportDetailResponse>> CreateAsync(
        Guid reporterUserId,
        CreateReportRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<PagedResult<UserReportSummaryResponse>>> ListMyAsync(
        Guid reporterUserId,
        UserReportQuery query,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<UserReportDetailResponse>> GetMyByIdAsync(
        Guid reporterUserId,
        Guid reportId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<PagedResult<ManagerReportSummaryResponse>>> ListForManagerAsync(
        Guid managerUserId,
        ManagerReportQuery query,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<ManagerReportDetailResponse>> GetDetailForManagerAsync(
        Guid managerUserId,
        Guid reportId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<ManagerReportDetailResponse>> AssignAsync(
        Guid managerUserId,
        Guid reportId,
        AssignReportRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<ReportNoteResponse>> AddNoteAsync(
        Guid managerUserId,
        Guid reportId,
        AddReportNoteRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<ManagerReportDetailResponse>> UpdateStatusAsync(
        Guid managerUserId,
        Guid reportId,
        UpdateReportStatusRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<ManagerReportDetailResponse>> ModerateTargetAsync(
        Guid managerUserId,
        Guid reportId,
        ModerateReportTargetRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ManagerReportSummaryResponse>> MapManagerSummariesAsync(
        IReadOnlyList<Report> reports,
        CancellationToken cancellationToken = default);
}
