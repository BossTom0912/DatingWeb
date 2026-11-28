using DatingWeb.Application.Common;
using DatingWeb.Application.Food;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Food;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageOwnFoodItems)]
[Route("api/food-categories")]
public sealed class FoodCategoriesController : ApiControllerBase
{
    private readonly IFoodService _foodService;

    public FoodCategoriesController(IFoodService foodService)
    {
        _foodService = foodService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<FoodCategoryResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<FoodCategoryResponse>>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<FoodCategoryResponse>>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<FoodCategoryResponse>>>> List(
        CancellationToken cancellationToken)
    {
        return ToActionResult(await _foodService.GetCategoriesAsync(cancellationToken));
    }
}
