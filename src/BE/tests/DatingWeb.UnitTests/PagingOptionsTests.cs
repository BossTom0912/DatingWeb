using DatingWeb.Application.Common;
using Xunit;

namespace DatingWeb.UnitTests;

public class PagingOptionsTests
{
    private readonly PagingOptions _options = new();

    [Theory]
    [InlineData(1, 20)]
    [InlineData(5, 50)]
    [InlineData(10, 100)]
    public void Validate_ValidInputs_ReturnsNull(int pageNumber, int pageSize)
    {
        var error = _options.Validate(pageNumber, pageSize);
        Assert.Null(error);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(-1, 20)]
    public void Validate_PageNumberLessThanOne_ReturnsError(int pageNumber, int pageSize)
    {
        var error = _options.Validate(pageNumber, pageSize);
        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.ValidationOutOfRange, error.Code);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, -5)]
    [InlineData(1, 101)]
    [InlineData(1, 1000)]
    public void Validate_PageSizeOutOfRange_ReturnsError(int pageNumber, int pageSize)
    {
        var error = _options.Validate(pageNumber, pageSize);
        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.ValidationOutOfRange, error.Code);
    }

    [Fact]
    public void Normalize_NullInputs_ReturnsDefaults()
    {
        var (page, size) = _options.Normalize(null, null);
        Assert.Equal(1, page);
        Assert.Equal(20, size);
    }

    [Fact]
    public void Normalize_ExcessivePageSize_ClampsToMaxPageSize()
    {
        var (page, size) = _options.Normalize(2, 500);
        Assert.Equal(2, page);
        Assert.Equal(100, size);
    }
}
