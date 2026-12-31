#pragma warning disable CA1822 // The generated dispatcher calls every operation on a client instance.

using System.Text.RegularExpressions;
using InMemoryAws.EventBridge.Model;

namespace InMemoryAws;

// Partner event sources: the customer side (ActivateEventSource, DeactivateEventSource,
// DescribeEventSource, ListEventSources) and the SaaS partner side (CreatePartnerEventSource,
// DeletePartnerEventSource, DescribePartnerEventSource, ListPartnerEventSources,
// ListPartnerEventSourceAccounts, PutPartnerEvents).
//
// Only a registered SaaS partner can create a partner event source, and the cloud's account never is
// one: every partner-side operation is refused for the source's namespace, as AWS refuses it for an
// account outside it, so no source is ever shared with the account and the customer side finds none.
internal sealed partial class InternalEventBridgeClient
{
    private const string EventSourceNamePattern = @"aws\.partner(/[\.\-_A-Za-z0-9]+){2,}";
    private const string EventSourceNamePrefixPattern = @"[/\.\-_A-Za-z0-9]+";
    private const string PartnerEventSourceNamePrefixPattern = @"aws\.partner/[\.\-_A-Za-z0-9]+/[/\.\-_A-Za-z0-9]*";
    private const string AccountIdPattern = @"\d{12}";

    public ActivateEventSourceResponse ActivateEventSource(ActivateEventSourceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("ActivateEventSource", EventsArn($"event-source/{request.Name}"));
        ValidateEventSourceName(request.Name, "name");
        throw EventSourceOrBusNotFound(request.Name!);
    }

    public DeactivateEventSourceResponse DeactivateEventSource(DeactivateEventSourceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("DeactivateEventSource", EventsArn($"event-source/{request.Name}"));
        ValidateEventSourceName(request.Name, "name");
        throw EventSourceOrBusNotFound(request.Name!);
    }

    public DescribeEventSourceResponse DescribeEventSource(DescribeEventSourceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("DescribeEventSource", EventsArn($"event-source/{request.Name}"));
        ValidateEventSourceName(request.Name, "name");
        throw new InternalResourceNotFoundException($"Event source {request.Name} does not exist.");
    }

    public ListEventSourcesResponse ListEventSources(ListEventSourcesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("ListEventSources", EventsArn("event-source/*"));
        var violations = new List<string>();
        CheckPattern(violations, request.NamePrefix, "namePrefix", EventSourceNamePrefixPattern, maxLength: 256);
        ThrowIfViolations(violations);
        _ = EventBridgePage.Take(Array.Empty<EventSource>(), request.Limit, nextToken: null, out _);

        // No partner ever shares a source with the account.
        return new ListEventSourcesResponse { EventSources = [] }.SetCommonProperties();
    }

    public CreatePartnerEventSourceResponse CreatePartnerEventSource(CreatePartnerEventSourceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("CreatePartnerEventSource", EventsArn($"event-source/{request.Name}"));
        var violations = new List<string>();
        CheckPattern(violations, request.Name, "name", EventSourceNamePattern, maxLength: 256);
        CheckPattern(violations, request.Account, "account", AccountIdPattern, maxLength: 12, minLength: 12);
        ThrowIfViolations(violations);
        throw NotPartnerNamespace(request.Name!);
    }

    public DeletePartnerEventSourceResponse DeletePartnerEventSource(DeletePartnerEventSourceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("DeletePartnerEventSource", EventsArn($"event-source/{request.Name}"));
        var violations = new List<string>();
        CheckPattern(violations, request.Name, "name", EventSourceNamePattern, maxLength: 256);
        CheckPattern(violations, request.Account, "account", AccountIdPattern, maxLength: 12, minLength: 12);
        ThrowIfViolations(violations);
        throw NotPartnerNamespace(request.Name!);
    }

    public DescribePartnerEventSourceResponse DescribePartnerEventSource(DescribePartnerEventSourceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("DescribePartnerEventSource", EventsArn($"event-source/{request.Name}"));
        ValidateEventSourceName(request.Name, "name");
        throw NotPartnerNamespace(request.Name!);
    }

    public ListPartnerEventSourcesResponse ListPartnerEventSources(ListPartnerEventSourcesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("ListPartnerEventSources", EventsArn("event-source/*"));
        var violations = new List<string>();
        CheckPattern(violations, request.NamePrefix, "namePrefix", PartnerEventSourceNamePrefixPattern, maxLength: 256);
        ThrowIfViolations(violations);
        throw NotPartnerNamespace(request.NamePrefix!);
    }

    public ListPartnerEventSourceAccountsResponse ListPartnerEventSourceAccounts(ListPartnerEventSourceAccountsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("ListPartnerEventSourceAccounts", EventsArn("event-source/*"));
        ValidateEventSourceName(request.EventSourceName, "eventSourceName");
        throw NotPartnerNamespace(request.EventSourceName!);
    }

    public PutPartnerEventsResponse PutPartnerEvents(PutPartnerEventsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("PutPartnerEvents", EventsArn("event-source/*"));
        var entries = request.Entries ?? [];
        if (entries.Count is 0 or > 20)
        {
            var constraint = entries.Count == 0
                ? "Member must have length greater than or equal to 1"
                : "Member must have length less than or equal to 20";
            ThrowIfViolations([Violation($"[{string.Join(", ", entries.Select(_ => "PutPartnerEventsRequestEntry"))}]", "entries", constraint)]);
        }

        // The account is no partner's, so no source accepts its events: each entry fails in place.
        var results = entries.Select(_ => new PutPartnerEventsResultEntry
        {
            ErrorCode = "InvalidArgument",
            ErrorMessage = "Parameter Source is not valid. Reason: Caller AWS account is not whitelisted for the source."
        }).ToList();
        return new PutPartnerEventsResponse
        {
            FailedEntryCount = results.Count,
            Entries = results
        }.SetCommonProperties();
    }

    private static void ValidateEventSourceName(string? name, string member)
    {
        var violations = new List<string>();
        CheckPattern(violations, name, member, EventSourceNamePattern, maxLength: 256);
        ThrowIfViolations(violations);
    }

    /// <summary>Like <see cref="CheckPattern"/>, for an optional member: nothing to check when it is absent.</summary>
    private static void CheckPatternIfSet(List<string> violations, string? value, string member, string pattern, int maxLength, int minLength = 1)
    {
        if (value is not null)
        {
            CheckPattern(violations, value, member, pattern, maxLength, minLength);
        }
    }

    /// <summary>A string member's length and pattern constraints, worded as EventBridge's request validation words them.</summary>
    private static void CheckPattern(List<string> violations, string? value, string member, string pattern, int maxLength, int minLength = 1)
    {
        if (value is null)
        {
            violations.Add(NullViolation(member));
            return;
        }

        if (value.Length < minLength)
        {
            violations.Add(Violation(value, member, $"Member must have length greater than or equal to {minLength}"));
        }
        else if (value.Length > maxLength)
        {
            violations.Add(Violation(value, member, $"Member must have length less than or equal to {maxLength}"));
        }

        if (!Regex.IsMatch(value, $"^(?:{pattern})$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
        {
            violations.Add(Violation(value, member, $"Member must satisfy regular expression pattern: {pattern}"));
        }
    }

    /// <summary>
    /// The refusal of a partner-side operation for a caller outside the partner namespace: the
    /// source name's first two segments, <c>aws.partner/&lt;partner&gt;</c>.
    /// </summary>
    private static InternalValidationException NotPartnerNamespace(string name)
    {
        var segments = name.Split('/');
        var partnerNamespace = string.Join("/", segments.Take(2));
        return new InternalValidationException($"Caller is not whitelisted for the event source partner namespace {partnerNamespace}");
    }

    private static InternalResourceNotFoundException EventSourceOrBusNotFound(string name) =>
        new($"Event source {name} or event bus {name} does not exist.");
}
