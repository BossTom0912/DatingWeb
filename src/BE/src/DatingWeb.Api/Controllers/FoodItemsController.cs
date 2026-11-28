using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Food;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Food;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageOwnFoodItems)]
[Route("api/food-items")]
public sealed class FoodItemsController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly IFoodService _foodService;

    public FoodItemsController(
        ICurrentUserService currentUserService,
        IFoodService foodService)
    {
        _currentUserService = currentUserService;
        _foodService = foodService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<FoodItemResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<FoodItemResponse>>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<FoodItemResponse>>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<FoodItemResponse>>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<FoodItemResponse>>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<FoodItemResponse>>>> List(
        [FromQuery] FoodItemQuery query,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<IReadOnlyList<FoodItemResponse>>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _foodService.ListItemsAsync(userId, query, cancellationToken));
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<FoodItemResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<FoodItemResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<FoodItemResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<FoodItemResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<FoodItemResponse>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<FoodItemResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<FoodItemResponse>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<FoodItemResponse>>> Create(
        [FromBody] CreateFoodItemRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<FoodItemResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _foodService.CreateItemAsync(userId, request, cancellationToken));
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<FoodItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<FoodItemResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<FoodItemResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<FoodItemResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<FoodItemResponse>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<FoodItemResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<FoodItemResponse>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<FoodItemResponse>>> Update(
        Guid id,
        [FromBody] UpdateFoodItemRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<FoodItemResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _foodService.UpdateItemAsync(userId, id, request, cancellationToken));
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return Unauthorized(ApiResponse<object>.Failure(
                "Access token is invalid.",
                [new ApiError(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.")]));
        }

        return ToNoContentResult(await _foodService.DeleteItemAsync(userId, id, cancellationToken));
    }
}
