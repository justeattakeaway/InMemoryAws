// Translated from behavioral/sns/check_publish_batch_refused_entries_follow_their_ids_and_are_never_delivered.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.publish-batch-refused-entries-follow-their-ids-and-are-never-delivered</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishBatchRefusedEntriesFollowTheirIdsAndAreNeverDelivered
{
    private const string Tag = "publish-batch-partial";

    /// <summary>
    /// PublishBatch lists each refused entry at Failed under that entry's own Id, wherever it sits,
    /// while each accepted entry reaches subscribers with the MessageId the batch returned for it;
    /// no refused body is delivered until the entry is repaired.
    /// </summary>
    [Test]
    [DisplayName("sns.publish-batch-refused-entries-follow-their-ids-and-are-never-delivered")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var marker = FidelityContext.UniqueName("m");

        var topicArn = await CreateTopic(ctx, "sim2real-behav-pbt-", Tag);
        var (queueUrl, queueArn) = await CreateQueue(ctx, "sim2real-behav-pbq-", Tag, topicArn);
        var subArn = await Subscribe(ctx, topicArn, queueArn);
        await WaitConfirmed(ctx, subArn);

        var accepted = new Dictionary<string, string>
        {
            ["alpha-kept"] = $"{marker} alpha accepted",
            ["kilo-kept"] = $"{marker} kilo accepted",
            ["yankee-kept"] = $"{marker} yankee accepted",
        };
        var unparsable = $"{marker} bravo is not a JSON object";
        var longSubjectBody = $"{marker} mike carries a long subject";
        // Ids are out of lexical order and refusals sit at the first, third and fifth positions, so
        // a Failed list matched by position or by sorted Id would name the wrong defect.
        List<PublishBatchRequestEntry> entries =
        [
            new() { Id = "zulu-blank", Message = "" },
            new() { Id = "alpha-kept", Message = accepted["alpha-kept"] },
            new() { Id = "mike-subject", Message = longSubjectBody, Subject = new string('s', 101) },
            new() { Id = "kilo-kept", Message = accepted["kilo-kept"] },
            new() { Id = "bravo-structure", Message = unparsable, MessageStructure = "json" },
            new() { Id = "yankee-kept", Message = accepted["yankee-kept"] },
        ];
        var answer = await sns.PublishBatchAsync(new PublishBatchRequest { TopicArn = topicArn, PublishBatchRequestEntries = entries });

        var expectedFailed = new Dictionary<string, (string?, string?, bool?)>
        {
            ["zulu-blank"] = ("InvalidParameter", "Invalid parameter: Empty message", true),
            ["mike-subject"] = ("InvalidParameter", "Invalid parameter: Subject", true),
            ["bravo-structure"] = ("InvalidParameter", "Invalid parameter: Message Structure - JSON message body failed to parse", true),
        };
        var gotFailed = (answer.Failed ?? []).ToDictionary(f => f.Id, f => (f.Code, f.Message, f.SenderFault));
        Ensure(Py.Equal(gotFailed, expectedFailed), $"Failed entries by Id: expected {Py.Repr(expectedFailed)}, got {Py.Repr(gotFailed)}");
        var messageIds = (answer.Successful ?? []).ToDictionary(s => s.Id, s => s.MessageId);
        Ensure(messageIds.Keys.ToHashSet().SetEquals(accepted.Keys),
            $"Successful Ids: expected {Py.Repr(accepted.Keys.Order(StringComparer.Ordinal).ToList())}, got {Py.Repr(messageIds.Keys.Order(StringComparer.Ordinal).ToList())}");
        Ensure(messageIds.Values.Distinct().Count() == accepted.Count,
            $"accepted entries share a MessageId: {Py.Repr(messageIds.Values.Order(StringComparer.Ordinal).ToList())}");

        var (latency, envelopes) = await Collect(ctx, queueUrl, accepted.Values.ToHashSet());
        var late = await AbsentFor(() => Envelopes(ctx, queueUrl, waitSeconds: 1), latency);
        var delivered = new Dictionary<string, string?>();
        foreach (var e in envelopes.Concat(late))
        {
            delivered[Get(e, "Message") ?? "None"] = Get(e, "MessageId");
        }

        var expectedDelivered = accepted.Keys.ToDictionary(i => accepted[i], i => (string?)messageIds[i]);
        Ensure(Py.Equal(delivered, expectedDelivered),
            $"delivered body -> MessageId: expected only the accepted entries {Py.Repr(expectedDelivered)}, " +
            $"got {Py.Repr(delivered)}");

        var repairedBodies = new Dictionary<string, string>
        {
            ["zulu-blank"] = $"{marker} zulu now has a body",
            ["mike-subject"] = longSubjectBody,
            ["bravo-structure"] = $"{marker} bravo default text",
        };
        var repaired = await sns.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = topicArn,
            PublishBatchRequestEntries =
            [
                new() { Id = "zulu-blank", Message = repairedBodies["zulu-blank"] },
                new() { Id = "mike-subject", Message = longSubjectBody, Subject = new string('s', 100) },
                new()
                {
                    Id = "bravo-structure", MessageStructure = "json",
                    Message = new JsonObject { ["default"] = repairedBodies["bravo-structure"] }.ToJsonString(),
                },
            ],
        });
        Ensure((repaired.Failed ?? []).Count == 0, $"the repaired entries were refused: {Py.Repr(Rows(repaired.Failed))}");
        var fixedIds = (repaired.Successful ?? []).ToDictionary(s => s.Id, s => s.MessageId);
        Ensure(fixedIds.Keys.ToHashSet().SetEquals(repairedBodies.Keys),
            $"repaired Successful Ids: expected {Py.Repr(repairedBodies.Keys.Order(StringComparer.Ordinal).ToList())}, got {Py.Repr(fixedIds.Keys.Order(StringComparer.Ordinal).ToList())}");
        var (_, after) = await Collect(ctx, queueUrl, repairedBodies.Values.ToHashSet());
        var deliveredFixed = new Dictionary<string, string?>();
        foreach (var e in after)
        {
            deliveredFixed[Get(e, "Message") ?? "None"] = Get(e, "MessageId");
        }

        var expectedFixed = repairedBodies.Keys.ToDictionary(i => repairedBodies[i], i => (string?)fixedIds[i]);
        Ensure(Py.Equal(deliveredFixed, expectedFixed),
            $"repaired body -> MessageId: expected {Py.Repr(expectedFixed)}, got {Py.Repr(deliveredFixed)}");
    }

    /// <summary>Poll until the queue subscription no longer reports a pending confirmation.</summary>
    private static async Task WaitConfirmed(FidelityContext ctx, string subArn, double budgetS = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var attrs = (await ctx.Sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = subArn })).Attributes;
            if (attrs.GetValueOrDefault("PendingConfirmation") == "false")
            {
                return;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"subscription still pending after {budgetS}s: {Py.Repr(attrs)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>Receive until every body in <paramref name="bodies"/> arrived; returns (seconds, every envelope seen).</summary>
    private static async Task<(double Seconds, List<JsonObject> Seen)> Collect(FidelityContext ctx, string url, HashSet<string> bodies, double budgetS = 90.0)
    {
        var start = FidelityTime.StartNew();
        var seen = new List<JsonObject>();
        while (!bodies.IsSubsetOf(seen.Select(e => Get(e, "Message") ?? "")))
        {
            if (start.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"after {budgetS}s only {Py.Repr(seen.Select(e => Get(e, "Message")).Order(StringComparer.Ordinal).ToList())} arrived; " +
                           $"expected {Py.Repr(bodies.Order(StringComparer.Ordinal).ToList())}");
            }

            seen.AddRange(await Envelopes(ctx, url, waitSeconds: 1));
        }

        return (start.Elapsed.TotalSeconds, seen);
    }

    /// <summary>Everything <paramref name="observe"/> returned over <c>max(floorS, factor * latencyS)</c> seconds.</summary>
    private static async Task<List<JsonObject>> AbsentFor(Func<Task<List<JsonObject>>> observe, double latencyS, double factor = 3.0, double floorS = 10.0)
    {
        var deadline = FidelityTime.StartNew();
        var window = TimeSpan.FromSeconds(Math.Max(floorS, factor * latencyS));
        var seen = new List<JsonObject>();
        while (true)
        {
            seen.AddRange(await observe());
            if (deadline.Elapsed >= window)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
