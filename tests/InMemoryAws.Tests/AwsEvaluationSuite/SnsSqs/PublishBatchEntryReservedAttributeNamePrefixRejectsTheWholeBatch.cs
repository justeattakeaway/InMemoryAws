// Translated from behavioral/sns__sqs/check_publish_batch_entry_reserved_attribute_name_prefix_rejects_the_whole_batch.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.publish-batch-entry-reserved-attribute-name-prefix-rejects-the-whole-batch</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishBatchEntryReservedAttributeNamePrefixRejectsTheWholeBatch
{
    private const string Tag = "snsq-resv";

    private static readonly (string, string) Refused =
        ("ParameterValueInvalid", "Message attribute names starting with 'AWS.' or 'Amazon.' are reserved for use by Amazon.");

    /// <summary>
    /// A PublishBatch with one entry using the reserved "AWS." attribute prefix is refused whole
    /// with its exact message: neither entry reaches the queue before a later marker, and the clean
    /// entry resent alone arrives exactly once.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.publish-batch-entry-reserved-attribute-name-prefix-rejects-the-whole-batch")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-behav-snsq-resv-topic-", Tag);
        var (queueUrl, queueArn) = await CreateQueue(ctx, "sim2real-behav-snsq-resv-queue-", Tag, topicArn);
        await Subscribe(ctx, topicArn, queueArn);

        var runId = FidelityContext.UniqueName("snsq-resv-");
        // Positive control: a one-entry batch on the same wiring is delivered.
        var calibrationBody = $"{runId}-calibration";
        await PublishOne(sns, topicArn, "calib", calibrationBody);
        await DrainUntil(ctx, queueUrl, [calibrationBody]);

        var siblingBody = $"{runId}-sibling";
        var taintedBody = $"{runId}-tainted";
        var (code, message) = await Refusal(() => sns.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = topicArn,
            PublishBatchRequestEntries =
            [
                new() { Id = "clean", Message = siblingBody },
                new()
                {
                    Id = "tainted", Message = taintedBody,
                    MessageAttributes = new() { ["AWS.ReservedTag"] = new SnsMessageAttributeValue { DataType = "String", StringValue = "x" } },
                },
            ],
        }));
        Ensure((code, message) == Refused, $"expected {Py.Repr(Refused)}, got {Py.Repr((code, message))}");

        // A marker published after the refused batch bounds its absence: once the marker is
        // drained, neither entry of the refused batch may have been delivered.
        var markerBody = $"{runId}-marker";
        await PublishOne(sns, topicArn, "marker", markerBody);
        var beforeMarker = await DrainUntil(ctx, queueUrl, [markerBody]);
        var leaked = beforeMarker.Where(m => m == siblingBody || m == taintedBody).ToList();
        Ensure(leaked.Count == 0, $"the refused batch must deliver no entry, but {Py.Repr(leaked)} arrived before the marker");

        // Repair: the clean entry alone, followed by a second marker, arrives exactly once.
        var resp = await PublishOne(sns, topicArn, "clean", siblingBody);
        Ensure((resp.Failed ?? []).Count == 0, $"expected the repaired batch to succeed, got {Py.Repr(Rows(resp.Failed))}");
        Ensure((resp.Successful ?? []).Select(r => r.Id).SequenceEqual(["clean"]),
            $"expected one Successful entry 'clean', got {Py.Repr(Rows(resp.Successful))}");
        var afterBody = $"{runId}-after";
        await PublishOne(sns, topicArn, "after", afterBody);
        var seen = await DrainUntil(ctx, queueUrl, [siblingBody, afterBody]);
        var counts = (seen.Count(m => m == siblingBody), seen.Count(m => m == taintedBody));
        Ensure(counts == (1, 0),
            $"expected the repaired entry once and the tainted entry never, got (sibling, tainted) = {Py.Repr(counts)} in {Py.Repr(seen)}");
    }

    private static Task<PublishBatchResponse> PublishOne(Amazon.SimpleNotificationService.AmazonSimpleNotificationServiceClient sns, string topicArn, string id, string message) =>
        sns.PublishBatchAsync(new PublishBatchRequest { TopicArn = topicArn, PublishBatchRequestEntries = [new() { Id = id, Message = message }] });

    /// <summary>Receive and delete until every Message in <paramref name="wanted"/> has arrived; returns every Message seen.</summary>
    private static async Task<List<string>> DrainUntil(FidelityContext ctx, string queueUrl, HashSet<string> wanted, double timeoutS = 60.0)
    {
        var sqs = ctx.Sqs;
        var seen = new List<string>();
        var deadline = FidelityTime.StartNew();
        while (!wanted.IsSubsetOf(seen))
        {
            Ensure(deadline.Elapsed < TimeSpan.FromSeconds(timeoutS),
                $"{Py.Repr(SortedSet(wanted.Except(seen)))} never arrived within {timeoutS:F0}s; saw {Py.Repr(seen)}");
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });
            foreach (var msg in resp.Messages ?? [])
            {
                await sqs.DeleteMessageAsync(queueUrl, msg.ReceiptHandle);
                seen.Add(JsonNode.Parse(msg.Body ?? "{}")!["Message"] is JsonValue v ? v.GetValue<string>() : "");
            }
        }

        return seen;
    }
}
