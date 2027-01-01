using DatingWeb.Application.Common;
using DatingWeb.Infrastructure.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DatingWeb.UnitTests;

public class DbExceptionMapperTests
{
    private readonly DbExceptionMapper _mapper = new();

    [Fact]
    public void Map_DbUpdateConcurrencyException_ReturnsConflictWithPiggyGoalConcurrencyCode()
    {
        var ex = new DbUpdateConcurrencyException("Optimistic concurrency conflict");

        var status = _mapper.GetStatusCode(ex);
        var error = _mapper.Map(ex);

        Assert.Equal(ApplicationResultStatus.Conflict, status);
        Assert.Equal(ErrorCodes.PiggyGoalConcurrencyConflict, error.Code);
        Assert.DoesNotContain("Optimistic concurrency conflict", error.Message);
    }

    [Fact]
    public void Map_UnexpectedException_ReturnsInternalServerErrorWithSanitizedMessage()
    {
        var ex = new InvalidOperationException("Fatal SQL database Server=10.0.0.1;Password=secret; crashed.");

        var status = _mapper.GetStatusCode(ex);
        var error = _mapper.Map(ex);

        Assert.Equal(ApplicationResultStatus.InternalServerError, status);
        Assert.Equal(ErrorCodes.CommonUnexpectedError, error.Code);
        Assert.DoesNotContain("10.0.0.1", error.Message);
        Assert.DoesNotContain("secret", error.Message);
        Assert.DoesNotContain("SQL", error.Message);
    }

    [Theory]
    [InlineData(ErrorCodes.CoupleConcurrencyConflict)]
    [InlineData(ErrorCodes.DatePlanConcurrencyConflict)]
    [InlineData(ErrorCodes.FoodItemConcurrencyConflict)]
    [InlineData(ErrorCodes.MemoryConcurrencyConflict)]
    [InlineData(ErrorCodes.FileConcurrencyConflict)]
    [InlineData(ErrorCodes.PiggyGoalConcurrencyConflict)]
    public void Map_DbUpdateConcurrencyException_WithParameterizedCode_ReturnsExpectedConcurrencyCode(string expectedCode)
    {
        var ex = new DbUpdateConcurrencyException("Optimistic concurrency conflict");

        var error = _mapper.Map(ex, expectedCode);
        var failure = _mapper.MapFailure<object>(ex, expectedCode);

        Assert.Equal(expectedCode, error.Code);
        Assert.Equal(ApplicationResultStatus.Conflict, failure.Status);
        Assert.Equal(expectedCode, failure.Error?.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Map_DbUpdateConcurrencyException_WithBlankCode_FallsBackToPiggyGoalConcurrencyConflict(string? concurrencyCode)
    {
        var ex = new DbUpdateConcurrencyException("Optimistic concurrency conflict");

        var error = _mapper.Map(ex, concurrencyCode);

        Assert.Equal(ErrorCodes.PiggyGoalConcurrencyConflict, error.Code);
    }
}
