using System.Text.Json;
using HealthPortal.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace HealthPortal.UnitTests;

public class BillsControllerTests
{
    private readonly Mock<IApiClient> _api = new();
    private BillsController CreateController() => new(_api.Object, NullLogger<BillsController>.Instance);

    [Fact]
    public async Task Get_ReturnsExactlyWhatTheApiClientReturns()
    {
        IReadOnlyList<BillDto> bills =
        [
            new(1, "Northgate Imaging", "MRI, left knee", new DateOnly(2026, 10, 2), 1840.00m, 612.50m, BillStatus.Negotiating),
            new(3, "Brookfield Family Clinic", "Annual physical", new DateOnly(2026, 11, 5), 420.00m, null, BillStatus.Uploaded),
        ];
        _api.Setup(a => a.GetBillsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(bills);

        var result = await CreateController().Get(TestContext.Current.CancellationToken);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Same(bills, ok.Value);
        _api.Verify(a => a.GetBillsAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Get_Returns502ProblemDetails_WhenApiIsUnreachable()
    {
        _api.Setup(a => a.GetBillsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Connection refused (localhost:5200) internal-detail"));

        var result = await CreateController().Get(TestContext.Current.CancellationToken);

        var problemResult = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status502BadGateway, problemResult.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(problemResult.Value);
        Assert.Equal(StatusCodes.Status502BadGateway, problem.Status);
        // The caller must not learn internal hosts, ports or exception text.
        Assert.DoesNotContain("internal-detail", JsonSerializer.Serialize(problem));
        Assert.DoesNotContain("5200", JsonSerializer.Serialize(problem));
    }
}
