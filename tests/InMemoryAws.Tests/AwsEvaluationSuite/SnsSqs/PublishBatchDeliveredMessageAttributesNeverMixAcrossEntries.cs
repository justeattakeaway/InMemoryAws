// Translated from behavioral/sns__sqs/check_publish_batch_delivered_message_attributes_never_mix_across_entries.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.publish-batch-delivered-message-attributes-never-mix-across-entries</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishBatchDeliveredMessageAttributesNeverMixAcrossEntries
{
    private const string Tag = "snsq-xmix";

    /// <summary>
    /// PublishBatch returns one MessageId per entry, and the subscribed queue's envelope for each
    /// MessageId carries exactly that entry's own Message and MessageAttributes, never a body,
    /// attribute set, value or type that belongs to a sibling entry in the same batch.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.publish-batch-delivered-message-attributes-never-mix-across-entries")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-behav-snsq-xmix-topic-", Tag);
        var (queueUrl, queueArn) = await CreateQueue(ctx, "sim2real-behav-snsq-xmix-queue-", Tag, topicArn);
        var subArn = await Subscribe(ctx, topicArn, queueArn);
        await WaitConfirmed(ctx, subArn);

        var runId = FidelityContext.UniqueName("snsq-xmix-");
        var entries = new (string Id, string Message, (string Name, string Type, string Value)[] Attrs)[]
        {
            ("amber", $"{runId}-amber-body", [("hue", "String", "amber-hue"), ("level", "Number", "11")]),
            ("slate", $"{runId}-slate-body", [("hue", "String", "slate-hue")]),
            ("moss", $"{runId}-moss-body", [("hue", "String", "moss-hue"), ("level", "Number", "33"), ("tone", "String", "moss-tone")]),
        };

        var resp = await sns.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = topicArn,
            PublishBatchRequestEntries = entries.Select(e => new PublishBatchRequestEntry
            {
                Id = e.Id, Message = e.Message,
                MessageAttributes = e.Attrs.ToDictionary(a => a.Name, a => new SnsMessageAttributeValue { DataType = a.Type, StringValue = a.Value }),
            }).ToList(),
        });
        Ensure((resp.Failed ?? []).Count == 0, $"PublishBatch reported Failed entries: {Py.Repr(Rows(resp.Failed))}");
        var messageIds = (resp.Successful ?? []).ToDictionary(e => e.Id, e => e.MessageId);
        Ensure(messageIds.Keys.ToHashSet().SetEquals(entries.Select(e => e.Id)),
            $"PublishBatch succeeded for {Py.Repr(SortedSet(messageIds.Keys))}, expected {Py.Repr(SortedSet(entries.Select(e => e.Id)))}");
        Ensure(messageIds.Values.Distinct().Count() == messageIds.Count, $"PublishBatch returned a repeated MessageId across entries: {Py.Repr(messageIds)}");

        var envelopes = await CollectEnvelopes(ctx, queueUrl, messageIds.Values.ToHashSet());

        foreach (var (entryId, message, attrs) in entries)
        {
            var mid = messageIds[entryId];
            Ensure(Get(envelopes[mid], "Message") == message,
                $"entry {Py.Repr(entryId)} (MessageId {mid}) arrived with Message {Py.Repr(Get(envelopes[mid], "Message"))}, expected {Py.Repr(message)}");
            var delivered = envelopes[mid]["MessageAttributes"]!.AsObject();
            var wantKeys = attrs.Select(a => a.Name).ToHashSet();
            Ensure(delivered.Select(kv => kv.Key).ToHashSet().SetEquals(wantKeys),
                $"entry {Py.Repr(entryId)} (MessageId {mid}) arrived with attribute keys " +
                $"{Py.Repr(SortedSet(delivered.Select(kv => kv.Key)))}, expected exactly {Py.Repr(SortedSet(wantKeys))}");
            foreach (var (attrName, wantType, wantValue) in attrs)
            {
                var got = delivered[attrName]!.AsObject();
                Ensure(Get(got, "Type") == wantType && Get(got, "Value") == wantValue,
                    $"entry {Py.Repr(entryId)} (MessageId {mid}) attribute {Py.Repr(attrName)} arrived as " +
                    $"{ReprJson(got)}, expected Type={Py.Repr(wantType)} Value={Py.Repr(wantValue)}");
            }
        }
    }

    /// <summary>Wait until the subscription is confirmed.</summary>
    private static async Task WaitConfirmed(FidelityContext ctx, string subArn)
    {
        var deadline = FidelityTime.StartNew();
        string? pending = null;
        while (deadline.Elapsed < TimeSpan.FromSeconds(60))
        {
            pending = (await ctx.Sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = subArn }))
                .Attributes["PendingConfirmation"];
            if (pending == "false")
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"subscription still PendingConfirmation={Py.Repr(pending)} after 60s");
    }

    private static string StraysRepr(List<JsonObject> strays) => "[" + string.Join(", ", strays.Select(ReprJson)) + "]";

    private static string Clip(string text) => text.Length <= 300 ? text : text[..300];

    /// <summary>
    /// Long-poll the queue until every id in <paramref name="wantedIds"/> has a parsed JSON envelope,
    /// keyed by its MessageId; one extra receive runs after the last wanted id lands, to catch a stray.
    /// </summary>
    private static async Task<Dictionary<string, JsonObject>> CollectEnvelopes(FidelityContext ctx, string queueUrl, HashSet<string> wantedIds, double timeoutS = 40.0)
    {
        var sqs = ctx.Sqs;
        var envelopes = new Dictionary<string, JsonObject>();
        var strays = new List<JsonObject>();
        var deadline = FidelityTime.StartNew();
        var extraPass = false;
        while (true)
        {
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });
            foreach (var msg in resp.Messages ?? [])
            {
                var body = JsonNode.Parse(msg.Body)!.AsObject();
                var mid = Get(body, "MessageId");
                if (mid is not null && wantedIds.Contains(mid))
                {
                    envelopes.TryAdd(mid, body);
                }
                else
                {
                    strays.Add(body);
                }

                await sqs.DeleteMessageAsync(queueUrl, msg.ReceiptHandle);
            }

            if (extraPass)
            {
                break;
            }

            if (wantedIds.IsSubsetOf(envelopes.Keys))
            {
                extraPass = true;
            }
            else if (deadline.Elapsed >= TimeSpan.FromSeconds(timeoutS))
            {
                throw Fail($"{envelopes.Count} of {wantedIds.Count} entries' envelopes arrived within {timeoutS:F0}s; " +
                    $"strays seen {Clip(StraysRepr(strays))}");
            }
        }

        Ensure(strays.Count == 0, $"the queue received envelope(s) outside the published MessageIds: {Clip(StraysRepr(strays))}");
        return envelopes;
    }
}
