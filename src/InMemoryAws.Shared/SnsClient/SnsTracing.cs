using InMemoryAws.Sqs.Model;

namespace InMemoryAws;

/// <summary>
/// X-Ray trace context through SNS: the publisher's <c>X-Amzn-Trace-Id</c> header reaches an SQS
/// subscriber as its <c>AWSTraceHeader</c>. A topic whose <c>TracingConfig</c> is <c>PassThrough</c>
/// (the default) hands the header on unchanged; an <c>Active</c> topic records its own segment, so
/// the queue gets the publisher's root and sampling decision under a parent the topic minted.
/// No trace is started for a publish that brings none.
/// </summary>
internal static class SnsTracing
{
    /// <summary>The HTTP header a publisher sends its trace context in.</summary>
    public const string HeaderName = "X-Amzn-Trace-Id";

    /// <summary>
    /// The trace header SNS delivers for a publish that came with <paramref name="publisherHeader"/>
    /// to a topic traced as <paramref name="tracingConfig"/>; <see langword="null"/> when there is
    /// none, or it is not a header SQS would keep.
    /// </summary>
    public static string? ForDelivery(string? publisherHeader, string? tracingConfig)
    {
        if (string.IsNullOrEmpty(publisherHeader)
            || !SqsRequestValidation.IsWellFormedTraceHeader(new MessageSystemAttributeValue { DataType = "String", StringValue = publisherHeader }))
        {
            return null;
        }

        if (!string.Equals(tracingConfig, "Active", StringComparison.Ordinal))
        {
            return publisherHeader;
        }

        var parts = publisherHeader!.Split(';')
            .Where(part => !part.StartsWith("Parent=", StringComparison.Ordinal))
            .ToList();
        var parent = "Parent=" + Guid.NewGuid().ToString("N").Remove(16);
        var root = parts.FindIndex(part => part.StartsWith("Root=", StringComparison.Ordinal));
        parts.Insert(root + 1, parent);
        return string.Join(";", parts);
    }
}
