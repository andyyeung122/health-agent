namespace EmailAPI;

public record EmailMessage(string To, string Subject, string Body);

public interface IEmailSender
{
    // Throws EmailDeliveryException when the mail server can't take the message.
    Task SendAsync(EmailMessage message, CancellationToken ct);
}

public class EmailDeliveryException(string message, Exception inner) : Exception(message, inner);
