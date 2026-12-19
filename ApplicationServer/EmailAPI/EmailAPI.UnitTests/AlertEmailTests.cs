using EmailAPI.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace EmailAPI.UnitTests;

public class AlertEmailTests
{
    private readonly Mock<IEmailSender> _sender = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private EmailsController CreateController() => new(_sender.Object, NullLogger<EmailsController>.Instance,
        Options.Create(new AlertRecipientsOptions { To = ["ops@example.com", "dev@example.com"] }));

    private static AlertRequest Valid() => new(
        App: "WebAPI", Environment: "Production", Instance: "3f2a9c1b7d4e", Level: "Error",
        Category: "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", EventId: 1,
        Template: "An unhandled exception has occurred while executing the request.",
        Exceptions: "Npgsql.NpgsqlException\n   at Npgsql.Connect()\n--- inner: System.Net.Sockets.SocketException\n",
        TraceId: "4bf92f3577b34da6a3ce929d0e0e4736", OccurredAt: new DateTimeOffset(2026, 12, 19, 15, 4, 5, TimeSpan.Zero),
        Suppressed: 12);

    [Fact]
    public async Task Alert_Valid_SendsOneEmailPerConfiguredRecipient_Returns204()
    {
        var result = await CreateController().Alert(Valid(), Ct);

        Assert.IsType<NoContentResult>(result);
        foreach (var to in new[] { "ops@example.com", "dev@example.com" })
            _sender.Verify(s => s.SendAsync(It.Is<EmailMessage>(m => m.To == to
                && m.Subject == "[Health Agent alert] WebAPI Error in Production: Npgsql.NpgsqlException"
                && m.Body.Contains("12 similar alerts were suppressed")
                && m.Body.Contains("Message template: An unhandled exception has occurred while executing the request.")
                && m.Body.Contains("--- inner: System.Net.Sockets.SocketException")
                && m.Body.Contains("2026-12-19 15:04:05 UTC")), It.IsAny<CancellationToken>()), Times.Once);
        _sender.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Alert_WithoutException_NamesTheCategoryInTheSubject_AndSaysNothingWasSuppressed()
    {
        await CreateController().Alert(Valid() with { Exceptions = "", Suppressed = 0, Level = "Critical" }, Ct);

        _sender.Verify(s => s.SendAsync(It.Is<EmailMessage>(m =>
            m.Subject == "[Health Agent alert] WebAPI Critical in Production: Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware"
            && !m.Body.Contains("suppressed")), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    public static TheoryData<AlertRequest> Invalid() =>
    [
        Valid() with { Level = "Warning" },
        Valid() with { App = "" },
        Valid() with { App = "WebAPI\r\nBcc: x@example.com" },   // header injection through the subject
        Valid() with { Environment = new string('e', 201) },
        Valid() with { Instance = "host name" },
        Valid() with { Category = "Cat<script>" },
        Valid() with { Template = new string('t', 1_001) },
        Valid() with { Exceptions = new string('x', 16 * 1024 + 1) },
        Valid() with { TraceId = "not-a-trace-id" },
        Valid() with { Suppressed = -1 },
        Valid() with { Template = null! },
    ];

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task Alert_Invalid_Returns400_AndSendsNothing(AlertRequest request)
    {
        var result = await CreateController().Alert(request, Ct);

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode);
        _sender.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Alert_AnOddTopExceptionLine_FallsBackToTheCategoryInTheSubject()
    {
        await CreateController().Alert(Valid() with { Exceptions = "Weird type\r\nBcc: x@example.com\n" }, Ct);

        _sender.Verify(s => s.SendAsync(It.Is<EmailMessage>(m => !m.Subject.Contains('\r') && !m.Subject.Contains("Bcc")
            && m.Subject.EndsWith("ExceptionHandlerMiddleware")), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Alert_SenderFails_Returns502()
    {
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new EmailDeliveryException("smtp failed", new IOException()));

        var result = await CreateController().Alert(Valid(), Ct);

        Assert.Equal(StatusCodes.Status502BadGateway, Assert.IsType<ObjectResult>(result).StatusCode);
    }
}
