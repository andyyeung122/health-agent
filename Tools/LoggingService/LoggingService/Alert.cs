using System.Text;
using System.Text.Json.Serialization;

namespace LoggingService;

// The whole body of POST /emails/alert. Only these fields ever leave the app: no rendered message,
// no log arguments, no exception messages (spec/SPEC-logging.md, "What an alert contains").
public sealed record Alert(
    string App,
    string Environment,
    string Instance,
    string Level,
    string Category,
    int EventId,
    string Template,
    string Exceptions,
    string? TraceId,
    DateTimeOffset OccurredAt,
    int Suppressed = 0)
{
    public const int MaxTemplateLength = 1_000;
    public const int MaxExceptionsLength = 16 * 1024;

    // Exceptions starts with the top exception's type name; empty when there is no exception.
    [JsonIgnore]
    public string TopExceptionType => Exceptions.Split('\n', 2)[0];

    public static string Cut(string value, int max) => value.Length <= max ? value : value[..max];

    // Type name and stack trace of each exception in the chain. Never Message, Data or ToString():
    // those carry values (an email in a message, a SQL parameter in a provider's text).
    public static string Summarize(Exception? exception)
    {
        if (exception is null) return "";
        var text = new StringBuilder();
        Append(exception, "", text);
        return Cut(text.ToString(), MaxExceptionsLength);
    }

    private static void Append(Exception exception, string prefix, StringBuilder text)
    {
        if (text.Length > MaxExceptionsLength) return; // it will be cut anyway
        text.Append(prefix).Append(exception.GetType().FullName).Append('\n');
        if (exception.StackTrace is { } stack) text.Append(stack).Append('\n');

        IEnumerable<Exception> inners = exception is AggregateException aggregate
            ? aggregate.InnerExceptions
            : exception.InnerException is { } inner ? [inner] : [];
        foreach (var each in inners) Append(each, "--- inner: ", text);
    }
}
