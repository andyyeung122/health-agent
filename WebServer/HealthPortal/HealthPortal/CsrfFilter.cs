using System.Security.Cryptography;
using System.Text;
using HealthPortal.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace HealthPortal;

// Synchronizer token: a signed-in mutation must echo the session's CSRF token in X-CSRF-Token.
public class CsrfFilter : IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext context)
    {
        var http = context.HttpContext;
        if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method) || HttpMethods.IsOptions(http.Request.Method)
            || !context.ActionDescriptor.EndpointMetadata.OfType<IAuthorizeData>().Any())
            return;

        var expected = http.User.FindFirst(AuthController.CsrfClaim)?.Value;
        var sent = http.Request.Headers["X-CSRF-Token"].ToString();
        if (expected is null || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(sent)))
            context.Result = new ObjectResult(new ProblemDetails { Title = "Missing or invalid CSRF token.", Status = StatusCodes.Status403Forbidden })
                { StatusCode = StatusCodes.Status403Forbidden };
    }

    public void OnActionExecuted(ActionExecutedContext context) { }
}
