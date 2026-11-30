using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using EventBridgeTag = Amazon.EventBridge.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the EventBridge checks each define for themselves, once: <c>_teardown</c> (a cleanup that
/// tolerates only the resource's own not-found codes), <c>_refusal</c> (the code and message a call
/// is refused with), the <c>sim2real</c>-tagged bus, rule and queue they set up, the queue policy
/// that admits EventBridge, and TestEventPattern's verdict for one event.
/// </summary>
public static class EventsFidelity
{
    /// <summary>The code an SQS call answers for a queue that no longer exists.</summary>
    public const string QueueGone = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>The code EventBridge answers for a bus, rule or target that no longer exists.</summary>
    public const string NotFound = "ResourceNotFoundException";

    /// <summary><c>[{"Key": "sim2real", "Value": CHECK}]</c>.</summary>
    public static List<EventBridgeTag> Tags(string check) => [new EventBridgeTag { Key = "sim2real", Value = check }];

    /// <summary><c>_teardown(undo, *not_found)</c>: runs <paramref name="undo"/>; only the named codes mean it is already gone.</summary>
    public static Func<Task> Teardown(Func<Task> undo, params string[] notFound)
    {
        ArgumentNullException.ThrowIfNull(undo);
        return async () =>
        {
            var error = await FidelityContext.CaptureError(undo);
            if (error is not null && !notFound.Contains(error.Code))
            {
                throw error.Exception;
            }
        };
    }

    /// <summary>
    /// <c>_refusal(fn)</c>: the <c>(code, message)</c> of the error <paramref name="call"/> raises; a
    /// success fails the check with <paramref name="unexpected"/>, which is given what came back.
    /// </summary>
    public static async Task<(string? Code, string? Message)> Refusal<T>(Func<Task<T>> call, Func<T, string>? unexpected = null)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(call);
        if (error is null)
        {
            throw Fail(unexpected is null ? $"expected the call to be refused, but it succeeded: {result}" : unexpected(result!));
        }

        return (error.Code, error.Message);
    }

    /// <summary>A bus named <paramref name="prefix"/> plus a unique suffix, tagged for the check; deleted at cleanup.</summary>
    public static async Task<(string Name, string Arn)> CreateBus(FidelityContext ctx, string prefix, string check)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var events = ctx.Events;
        var name = FidelityContext.UniqueName(prefix);
        var arn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = name, Tags = Tags(check) })).EventBusArn;
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = name }), NotFound));
        return (name, arn);
    }

    /// <summary>A queue named <paramref name="prefix"/> plus a unique suffix, tagged for the check; deleted at cleanup.</summary>
    public static async Task<(string Url, string Arn)> CreateQueue(FidelityContext ctx, string prefix, string check, Dictionary<string, string>? attributes = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName(prefix),
            Tags = new() { ["sim2real"] = check },
            Attributes = attributes,
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return (url, arn);
    }

    /// <summary>
    /// Sets a queue policy letting <c>events.amazonaws.com</c> send to the queue for the rules whose
    /// ARN is <paramref name="sourceArn"/> (<c>ArnEquals</c>), or starts with it when
    /// <paramref name="like"/> is set and it ends in <c>*</c> (<c>ArnLike</c>).
    /// </summary>
    public static Task AllowEventBridge(FidelityContext ctx, string queueUrl, string queueArn, string sourceArn, bool like = false)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
                ["Condition"] = new JsonObject { [like ? "ArnLike" : "ArnEquals"] = new JsonObject { ["aws:SourceArn"] = sourceArn } },
            }),
        };
        return ctx.Sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = queueUrl,
            Attributes = new() { ["Policy"] = EventsPatternMatrix.Dumps(policy) },
        });
    }

    /// <summary>The rule ARN prefix for every rule on a bus: its ARN with <c>:event-bus/</c> made <c>:rule/</c>, plus <c>/</c>.</summary>
    public static string RuleArnPrefix(string busArn)
    {
        ArgumentNullException.ThrowIfNull(busArn);
        var at = busArn.IndexOf(":event-bus/", StringComparison.Ordinal);
        return busArn[..at] + ":rule/" + busArn[(at + ":event-bus/".Length)..] + "/";
    }

    /// <summary>
    /// A rule on <paramref name="bus"/> matching <paramref name="pattern"/>, tagged for the check,
    /// with one target <paramref name="targetId"/> at <paramref name="targetArn"/>. Its cleanup
    /// removes the target, then deletes the rule. Returns the rule's name and ARN.
    /// </summary>
    public static async Task<(string Name, string Arn)> RoutedRule(
        FidelityContext ctx, string bus, string namePrefix, string pattern, string check, string targetArn, string targetId = "sink")
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var events = ctx.Events;
        var name = FidelityContext.UniqueName(namePrefix);
        var arn = (await events.PutRuleAsync(new PutRuleRequest { Name = name, EventBusName = bus, EventPattern = pattern, Tags = Tags(check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = name, EventBusName = bus }), NotFound));
        var put = await events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = name,
            EventBusName = bus,
            Targets = [new Target { Id = targetId, Arn = targetArn }],
        });
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = name, EventBusName = bus, Ids = [targetId] }), NotFound));
        Ensure((put.FailedEntryCount ?? 0) == 0, $"PutTargets refused the queue: {FailedTargets(put)}");
        return (name, arn);
    }

    /// <summary>A PutTargets response's <c>FailedEntries</c>, as the Python's <c>{...!r}</c> prints them.</summary>
    public static string FailedTargets(PutTargetsResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return EventsPatternMatrix.Repr((response.FailedEntries ?? []).Select(e => new Dictionary<string, object?>
        {
            ["TargetId"] = e.TargetId,
            ["ErrorCode"] = e.ErrorCode,
            ["ErrorMessage"] = e.ErrorMessage,
        }).ToList());
    }

    /// <summary>A PutEvents response's <c>Entries</c>, as the Python's <c>{...!r}</c> prints them.</summary>
    public static string EntriesRepr(PutEventsResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return EventsPatternMatrix.Repr((response.Entries ?? []).Select(EntryRepr).ToList());
    }

    /// <summary>One PutEvents result entry as boto3 hands it over: only the members present.</summary>
    public static Dictionary<string, object?> EntryRepr(PutEventsResultEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var result = new Dictionary<string, object?>();
        if (entry.EventId is not null)
        {
            result["EventId"] = entry.EventId;
        }

        if (entry.ErrorCode is not null)
        {
            result["ErrorCode"] = entry.ErrorCode;
        }

        if (entry.ErrorMessage is not null)
        {
            result["ErrorMessage"] = entry.ErrorMessage;
        }

        return result;
    }

    /// <summary>TestEventPattern's <c>Result</c> for <paramref name="event"/>, which must be a boolean.</summary>
    public static async Task<bool> Verdict(FidelityContext ctx, JsonNode pattern, JsonNode @event)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var result = (await ctx.Events.TestEventPatternAsync(new TestEventPatternRequest
        {
            EventPattern = EventsPatternMatrix.Dumps(pattern),
            Event = EventsPatternMatrix.Dumps(@event),
        })).Result;
        Ensure(result is not null, $"Result is not a boolean: {EventsPatternMatrix.Repr(result)}");
        return result.Value;
    }

    /// <summary>Every target id on a rule, following <c>NextToken</c>, sorted.</summary>
    public static async Task<List<string>> TargetIds(FidelityContext ctx, string rule, string bus)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return EventsPatternMatrix.Sorted((await Targets(ctx, rule, bus)).Select(t => t.Id));
    }

    /// <summary>Every target on a rule, following <c>NextToken</c>.</summary>
    public static async Task<List<Target>> Targets(FidelityContext ctx, string rule, string bus)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var targets = new List<Target>();
        string? token = null;
        do
        {
            var page = await ctx.Events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus, NextToken = token });
            targets.AddRange(page.Targets ?? []);
            token = page.NextToken;
        }
        while (!string.IsNullOrEmpty(token));

        return targets;
    }

    /// <summary>The bodies of the messages one receive gets, parsed (an unparseable one as <see langword="null"/>).</summary>
    public static async Task<List<JsonNode?>> ReceiveBodies(FidelityContext ctx, string url, int waitSeconds, bool delete = false)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Sqs;
        var messages = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = waitSeconds })).Messages ?? [];
        var bodies = new List<JsonNode?>();
        foreach (var message in messages)
        {
            try
            {
                bodies.Add(JsonNode.Parse(message.Body));
            }
            catch (System.Text.Json.JsonException)
            {
                bodies.Add(null);
            }

            if (delete)
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = message.ReceiptHandle });
            }
        }

        return bodies;
    }

    /// <summary>A delivered envelope's <c>detail.{key}</c> when it is a string, else <see langword="null"/>.</summary>
    public static string? DetailString(JsonNode? body, string key) =>
        body is JsonObject envelope && envelope["detail"] is JsonObject detail && detail[key] is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : null;
}
