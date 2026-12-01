using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The setup v1.0.2's <c>events__sqs</c> FIFO message-group checks share (no group, a group over
/// 100 characters; each Python file carries its own copy): a bus <c>sim2real-xsvc-{slug}-bus-</c>,
/// a content-deduplicated FIFO queue, a rule matching one source whose ARN alone the queue admits,
/// and the receive of every (marker, MessageGroupId) the queue holds.
/// </summary>
public static class EventsFifoGroupTarget
{
    /// <summary>The bus, rule and FIFO queue.</summary>
    public sealed record Setup(string Bus, string Rule, string QueueUrl, string QueueArn);

    /// <summary>Creates the bus, the FIFO queue and the rule, and admits the rule to the queue.</summary>
    public static async Task<Setup> Create(FidelityContext ctx, string check, string slug, string source)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName($"sim2real-xsvc-{slug}-bus-");
        var rule = FidelityContext.UniqueName($"sim2real-xsvc-{slug}-rule-");
        var queue = FidelityContext.UniqueName($"sim2real-xsvc-{slug}-q-") + ".fifo";

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queue,
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" },
            Tags = new() { ["sim2real"] = check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(source) }),
            Tags = Tags(check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);
        return new Setup(bus, rule, url, queueArn);
    }

    /// <summary>The (detail.marker, MessageGroupId) of every message in the first non-empty receive within 120 s, each deleted.</summary>
    public static async Task<List<(string? Marker, string? Group)>> Arrived(FidelityContext ctx, string url)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Sqs;
        var stop = FidelityTime.StartNew();
        var arrived = new List<(string?, string?)>();
        while (stop.Elapsed.TotalSeconds < 120 && arrived.Count == 0)
        {
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 5,
                MessageSystemAttributeNames = ["MessageGroupId"],
            });
            foreach (var msg in resp.Messages ?? [])
            {
                arrived.Add((JsonNode.Parse(msg.Body)?["detail"]?["marker"]?.GetValue<string>(), msg.Attributes?.GetValueOrDefault("MessageGroupId")));
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        return arrived;
    }
}
