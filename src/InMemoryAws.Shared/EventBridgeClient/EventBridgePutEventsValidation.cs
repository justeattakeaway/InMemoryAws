using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using InMemoryAws.EventBridge.Model;
using InMemoryAws.Http;

namespace InMemoryAws;

/// <summary>
/// PutEvents validation: the request-wide limits that refuse a request whole, and the per-entry
/// checks that fail one entry in place.
/// </summary>
internal static class EventBridgePutEventsValidation
{
    /// <summary>The most entries one PutEvents request may carry.</summary>
    private const int MaxEntries = 10;

    /// <summary>The most bytes the entries of one PutEvents request may total, as <see cref="EntrySize"/> counts them.</summary>
    private const int MaxRequestSize = 1024 * 1024;

    /// <summary>What an entry's <c>Time</c> adds to its size.</summary>
    private const int TimeSize = 14;

    /// <summary>The most characters an entry's DetailType may hold (characters, not UTF-8 bytes).</summary>
    private const int MaxDetailTypeLength = 128;

    /// <summary>
    /// Refuses a request whole when it has no entries or more than 10, when an entry breaks its
    /// model's constraints (an <c>EventBusName</c> outside its pattern, a <c>Resources</c> entry over
    /// 2048 characters, ...), or when its entries total more than 1 MiB.
    /// </summary>
    public static void ValidateRequest(List<PutEventsRequestEntry> entries)
    {
        if (entries.Count is 0 or > MaxEntries)
        {
            var constraint = entries.Count == 0
                ? "Member must have length greater than or equal to 1"
                : $"Member must have length less than or equal to {MaxEntries}";
            throw RequestError(
                $"1 validation error detected: Value '[{string.Join(", ", entries.Select(DescribeEntry))}]' at 'entries' " +
                $"failed to satisfy constraint: {constraint}");
        }

        var violations = new List<string>();
        for (var i = 0; i < entries.Count; i++)
        {
            EventBridgeRequestValidation.Validate_PutEventsRequestEntry(
                entries[i], "entries." + (i + 1).ToString(CultureInfo.InvariantCulture) + ".member", violations);
        }

        AwsValidation.ThrowIfAny(violations);

        if (entries.Sum(EntrySize) > MaxRequestSize)
        {
            throw RequestError("Total size of the entries in the request is over the limit.");
        }
    }

    /// <summary>
    /// An entry's size as EventBridge counts it against the request limit: the UTF-8 bytes of
    /// Source, DetailType, Detail and each Resources entry, plus 14 bytes when Time is set.
    /// See https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-putevents.html
    /// </summary>
    private static long EntrySize(PutEventsRequestEntry entry)
    {
        long size = entry.Time is null ? 0 : TimeSize;
        size += Utf8Length(entry.Source) + Utf8Length(entry.DetailType) + Utf8Length(entry.Detail);
        foreach (var resource in entry.Resources ?? [])
        {
            size += Utf8Length(resource);
        }
        return size;
    }

    private static int Utf8Length(string? value) => value is null ? 0 : Encoding.UTF8.GetByteCount(value);

    /// <summary>
    /// Whether an entry is valid. A valid entry's Detail is parsed into <paramref name="detail"/>;
    /// an invalid one gets the in-place <paramref name="failure"/> PutEvents returns for it.
    /// </summary>
    public static bool TryValidateEntry(
        PutEventsRequestEntry entry,
        [NotNullWhen(true)] out JsonObject? detail,
        [NotNullWhen(false)] out PutEventsResultEntry? failure)
    {
        detail = null;
        failure = MissingArgument(entry.Source, "Source")
                  ?? MissingArgument(entry.DetailType, "DetailType")
                  ?? MissingArgument(entry.Detail, "Detail");
        if (failure is not null)
        {
            return false;
        }

        if (entry.DetailType!.Length > MaxDetailTypeLength)
        {
            failure = new PutEventsResultEntry
            {
                ErrorCode = "InvalidArgument",
                ErrorMessage = $"Parameter DetailType is not valid. Reason: DetailType can't have more than {MaxDetailTypeLength} characters."
            };
            return false;
        }

        detail = EventBridgeEnvelope.ParseDetail(entry.Detail!);
        if (detail is null)
        {
            failure = new PutEventsResultEntry { ErrorCode = "MalformedDetail", ErrorMessage = "Detail is malformed." };
            return false;
        }
        return true;
    }

    private static PutEventsResultEntry? MissingArgument(string? value, string parameter) =>
        string.IsNullOrEmpty(value)
            ? new PutEventsResultEntry
            {
                ErrorCode = "InvalidArgument",
                ErrorMessage = $"Parameter {parameter} is not valid. Reason: {parameter} is a required argument."
            }
            : null;

    /// <summary>An entry as EventBridge echoes it in a validation message.</summary>
    private static string DescribeEntry(PutEventsRequestEntry entry)
    {
        var time = entry.Time is { } t
            ? t.ToUniversalTime().ToString("ddd MMM dd HH:mm:ss 'UTC' yyyy", CultureInfo.InvariantCulture)
            : "null";
        // An entry without Resources reads as an empty list, and EventBridge prints an absent one as null.
        var resources = entry.Resources is { Count: > 0 } r ? $"[{string.Join(", ", r)}]" : "null";

        // The model has no EventGroupId or KmsKeyIdentifier, and InternalMetadata is EventBridge's own.
        return $"PutEventsRequestEntry(time={time}, source={entry.Source ?? "null"}, resources={resources}, " +
               $"detailType={entry.DetailType ?? "null"}, eventGroupId=null, detail={entry.Detail ?? "null"}, " +
               $"eventBusName={entry.EventBusName ?? "null"}, traceHeader={entry.TraceHeader ?? "null"}, " +
               "kmsKeyIdentifier=null, internalMetadata=null)";
    }

    private static AwsServiceException RequestError(string message) =>
        new(message) { ErrorCode = "ValidationException" };
}
