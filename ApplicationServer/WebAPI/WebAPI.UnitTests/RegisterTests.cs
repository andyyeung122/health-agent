using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using WebAPI.Controllers;
using WebAPI.Models;

namespace WebAPI.UnitTests;

public class RegisterTests
{
    private const string Email = "new.user@example.com";
    private readonly Mock<UserManager<AppUser>> _users = new(Mock.Of<IUserStore<AppUser>>(), null!, null!, null!, null!, null!, null!, null!, null!);
    private readonly Mock<IEmailClient> _email = new();
    private readonly Mock<ILogger<AuthController>> _logger = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public RegisterTests() =>
        _users.Setup(u => u.CreateAsync(It.IsAny<AppUser>(), It.IsAny<string>())).ReturnsAsync(IdentityResult.Success);

    // Register needs neither tokens nor the database.
    private AuthController CreateController() => new(_users.Object, null!, null!, TimeProvider.System, _email.Object, _logger.Object);

    [Fact]
    public async Task Register_Success_SendsExactlyOneWelcomeEmail()
    {
        var result = await CreateController().Register(new Credentials(Email, "correct horse battery"), Ct);

        Assert.Equal(StatusCodes.Status201Created, Assert.IsType<StatusCodeResult>(result).StatusCode);
        _email.Verify(e => e.SendWelcomeAsync(Email, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Register_Failure_SendsNoEmail()
    {
        _users.Setup(u => u.CreateAsync(It.IsAny<AppUser>(), It.IsAny<string>()))
            .ReturnsAsync(IdentityResult.Failed(new IdentityError { Code = "DuplicateEmail", Description = "taken" }));

        await CreateController().Register(new Credentials(Email, "correct horse battery"), Ct);

        _email.VerifyNoOtherCalls();
    }

    [Theory]
    [MemberData(nameof(EmailFailures))]
    public async Task Register_StillSucceeds_WhenTheWelcomeEmailFails_AndLogsAWarningWithoutTheAddress(Exception failure)
    {
        _email.Setup(e => e.SendWelcomeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(failure);

        var result = await CreateController().Register(new Credentials(Email, "correct horse battery"), Ct);

        Assert.Equal(StatusCodes.Status201Created, Assert.IsType<StatusCodeResult>(result).StatusCode);
        _logger.Verify(l => l.Log(
            LogLevel.Warning,
            It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, _) => !$"{state}".Contains(Email)),
            It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    public static TheoryData<Exception> EmailFailures() =>
    [
        new HttpRequestException("EmailAPI unreachable"),  // down, or answered 502
        new TaskCanceledException("HttpClient.Timeout"),    // too slow
    ];
}
