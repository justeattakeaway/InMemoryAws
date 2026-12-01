// Translated from behavioral/sns__sqs/check_api_subscribe_leaves_queue_policy_unchanged.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.api-subscribe-leaves-queue-policy-unchanged</summary>
[Category("AwsEvaluationSuite")]
public sealed class ApiSubscribeLeavesQueuePolicyUnchanged
{
    private const string Check = "api-subscribe-leaves-queue-policy-unchanged";

    /// <summary>
    /// Subscribing a queue to a topic through the API leaves the queue's access policy exactly as
    /// the owner wrote it: one statement before, one after, and that statement alone carries delivery.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.api-subscribe-leaves-queue-policy-unchanged")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-subpol-t-", Check);
        var (url, queueArn) = await CreateQueue(ctx, "sim2real-xsvc-subpol-q-", Check);

        var ownerStatement = new JsonObject
        {
            ["Sid"] = "TopicDelivers",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "sns.amazonaws.com" },
            ["Action"] = "SQS:SendMessage",
            ["Resource"] = queueArn,
            ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = topicArn } },
        };
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new() { ["Policy"] = new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(ownerStatement.DeepClone()) }.ToJsonString() },
        });
        var before = await PollStatements(ctx, url, new JsonArray(ownerStatement.DeepClone()));

        var subArn = await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });
        var sub = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = subArn })).Attributes;
        Ensure(sub["PendingConfirmation"] == "false" && sub["Endpoint"] == queueArn,
            $"subscription pending={Py.Repr(sub["PendingConfirmation"])}, endpoint matches={(sub["Endpoint"] == queueArn ? "True" : "False")}");

        var afterSubscribe = await Statements(ctx, url);
        Ensure(JsonNode.DeepEquals(afterSubscribe, before),
            $"Subscribe changed the queue policy: {before!.AsArray().Count} statement(s) became " +
            $"{(afterSubscribe as JsonArray)?.Count}: {Repr(afterSubscribe)}");

        var marker = FidelityContext.UniqueName("note-");
        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = new JsonObject { ["marker"] = marker }.ToJsonString() });
        var bodies = new List<string>();
        var deadline = FidelityTime.StartNew();
        while (!string.Concat(bodies).Contains(marker, StringComparison.Ordinal) && deadline.Elapsed < TimeSpan.FromSeconds(90))
        {
            bodies.AddRange((await ReceiveAndDelete(ctx, url, waitSeconds: 10)).Select(m => m.Body));
        }

        Ensure(bodies.Count == 1 && JsonNode.DeepEquals(JsonNode.Parse(bodies[0]), new JsonObject { ["marker"] = marker }),
            $"the queue received {Py.Repr(bodies)}, expected exactly the published raw message");

        var afterDelivery = await Statements(ctx, url);
        Ensure(JsonNode.DeepEquals(afterDelivery, new JsonArray(ownerStatement.DeepClone())),
            $"after delivery the queue policy held {(afterDelivery as JsonArray)?.Count} statement(s): {Repr(afterDelivery)}");
    }

    private static string Repr(JsonNode? node) => node is null ? "None" : Py.Repr(JsonDocument.Parse(node.ToJsonString()).RootElement);

    private static async Task<JsonNode?> Statements(FidelityContext ctx, string url)
    {
        var raw = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes["Policy"];
        return JsonNode.Parse(raw)!["Statement"];
    }

    /// <summary>Read the queue policy until its statements equal <paramref name="want"/>.</summary>
    private static async Task<JsonNode?> PollStatements(FidelityContext ctx, string url, JsonArray want, double budgetS = 90)
    {
        var deadline = FidelityTime.StartNew();
        JsonNode? got = null;
        while (deadline.Elapsed < TimeSpan.FromSeconds(budgetS))
        {
            try
            {
                got = await Statements(ctx, url);
            }
            catch (KeyNotFoundException)
            {
                got = null;
            }

            if (JsonNode.DeepEquals(got, want))
            {
                return got;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }

        throw Fail($"queue policy statements were {Repr(got)}, expected {Repr(want)}");
    }
}
