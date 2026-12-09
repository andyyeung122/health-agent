using EmailAPI.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace EmailAPI.UnitTests;

public class EmailsControllerTests
{
    private readonly Mock<IEmailSender> _sender = new();
    private EmailsController CreateController() => new(_sender.Object, NullLogger<EmailsController>.Instance);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Welcome_ValidAddress_SendsOneWelcomeEmail_Returns204()
    {
        var result = await CreateController().Welcome(new WelcomeRequest("new.user@example.com"), Ct);

        Assert.IsType<NoContentResult>(result);
        _sender.Verify(s => s.SendAsync(
            It.Is<EmailMessage>(m => m.To == "new.user@example.com" && m.Subject == "Welcome to Health Agent" && m.Body.Length > 0),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("Bob <bob@example.com>")]              // display names aren't plain addresses
    [InlineData("a@example.com\r\nBcc: x@example.com")] // header injection
    [InlineData("a@example.com, b@example.com")]        // more than one recipient
    public async Task Welcome_InvalidAddress_Returns400_AndSendsNothing(string to)
    {
        var result = await CreateController().Welcome(new WelcomeRequest(to), Ct);

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode);
        _sender.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Welcome_SenderFails_Returns502_WithoutServerDetails()
    {
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new EmailDeliveryException("smtp.internal:587 refused: 535 auth failed", new IOException()));

        var result = await CreateController().Welcome(new WelcomeRequest("new.user@example.com"), Ct);

        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status502BadGateway, problem.StatusCode);
        var details = Assert.IsType<ProblemDetails>(problem.Value);
        Assert.DoesNotContain("smtp.internal", $"{details.Title} {details.Detail}");
    }
}
