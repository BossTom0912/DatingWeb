using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.SupportTickets;
using DatingWeb.Domain.Entities;

namespace DatingWeb.Application.SupportTickets;

public interface ISupportTicketService
{
    Task<ApplicationResult<SupportTicketDetailResponse>> CreateAsync(
        Guid userId,
        CreateSupportTicketRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<PagedResult<SupportTicketSummaryResponse>>> ListMyAsync(
        Guid userId,
        SupportTicketQuery query,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<SupportTicketDetailResponse>> GetMyByIdAsync(
        Guid userId,
        Guid ticketId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<SupportTicketMessageResponse>> ReplyByUserAsync(
        Guid userId,
        Guid ticketId,
        ReplySupportTicketRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<SupportTicketDetailResponse>> CloseByUserAsync(
        Guid userId,
        Guid ticketId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<PagedResult<SupportTicketSummaryResponse>>> ListForManagerAsync(
        Guid managerUserId,
        SupportTicketQuery query,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<SupportTicketDetailResponse>> GetDetailForManagerAsync(
        Guid managerUserId,
        Guid ticketId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<SupportTicketDetailResponse>> AssignAsync(
        Guid managerUserId,
        Guid ticketId,
        AssignSupportTicketRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<SupportTicketMessageResponse>> ReplyByManagerAsync(
        Guid managerUserId,
        Guid ticketId,
        ReplySupportTicketRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<SupportTicketDetailResponse>> UpdateByManagerAsync(
        Guid managerUserId,
        Guid ticketId,
        UpdateSupportTicketRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SupportTicketSummaryResponse>> MapSummariesAsync(
        IReadOnlyList<SupportTicket> tickets,
        CancellationToken cancellationToken = default);
}
