using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Manager;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Manager;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageContentTemplates)]
[Route("api/manager/templates")]
public sealed class ManagerContentTemplatesController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly IManagerContentService _managerContentService;

    public ManagerContentTemplatesController(
        ICurrentUserService currentUserService,
        IManagerContentService managerContentService)
    {
        _currentUserService = currentUserService;
        _managerContentService = managerContentService;
    }

    [HttpGet("food-categories")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ManagerFoodCategoryResponse>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ManagerFoodCategoryResponse>>>> ListFoodCategories(
        CancellationToken cancellationToken)
    {
        var result = await _managerContentService.ListFoodCategoriesAsync(cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("food-categories")]
    [ProducesResponseType(typeof(ApiResponse<ManagerFoodCategoryResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<ManagerFoodCategoryResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<ManagerFoodCategoryResponse>>> CreateFoodCategory(
        [FromBody] CreateFoodCategoryRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<ManagerFoodCategoryResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _managerContentService.CreateFoodCategoryAsync(userId, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPut("food-categories/{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<ManagerFoodCategoryResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<ManagerFoodCategoryResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<ManagerFoodCategoryResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<ManagerFoodCategoryResponse>>> UpdateFoodCategory(
        Guid id,
        [FromBody] UpdateFoodCategoryRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<ManagerFoodCategoryResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _managerContentService.UpdateFoodCategoryAsync(userId, id, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpGet("milestones")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ManagerMilestoneTemplateResponse>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ManagerMilestoneTemplateResponse>>>> ListMilestones(
        CancellationToken cancellationToken)
    {
        var result = await _managerContentService.ListMilestoneTemplatesAsync(cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("milestones")]
    [ProducesResponseType(typeof(ApiResponse<ManagerMilestoneTemplateResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<ManagerMilestoneTemplateResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<ManagerMilestoneTemplateResponse>), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ManagerMilestoneTemplateResponse>>> CreateMilestone(
        [FromBody] CreateMilestoneTemplateRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<ManagerMilestoneTemplateResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _managerContentService.CreateMilestoneTemplateAsync(userId, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPut("milestones/{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<ManagerMilestoneTemplateResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<ManagerMilestoneTemplateResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<ManagerMilestoneTemplateResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<ManagerMilestoneTemplateResponse>), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ManagerMilestoneTemplateResponse>>> UpdateMilestone(
        Guid id,
        [FromBody] UpdateMilestoneTemplateRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<ManagerMilestoneTemplateResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _managerContentService.UpdateMilestoneTemplateAsync(userId, id, request, cancellationToken);
        return ToActionResult(result);
    }
}
