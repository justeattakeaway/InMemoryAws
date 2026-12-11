// Translated from behavioral/sqs/check_fair_queue_sole_tenant_backlog_drains_past_noisy_threshold.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fair-queue-sole-tenant-backlog-drains-past-noisy-threshold</summary>
[Category("AwsEvaluationSuite")]
public sealed class FairQueueSoleTenantBacklogDrainsPastNoisyThreshold
{
    private const string Check = "fair-queue-sole-tenant-backlog-drains-past-noisy-threshold";
    private const string Tenant = "tenant-heavy";
    private const int Count = 40; // above the 30 in-flight messages at which one tenant can be judged noisy
    private const int MaxReceives = 25;

    /// <summary>
    /// On a standard queue whose whole backlog belongs to one MessageGroupId, receives keep
    /// delivering that tenant's messages while dozens of its messages are in flight: with no
    /// other tenant waiting, a tenant over the noisy threshold is neither dropped nor withheld.
    /// </summary>
    [Test]
    [DisplayName("sqs.fair-queue-sole-tenant-backlog-drains-past-noisy-threshold")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-fairsole-"),
            Attributes = new() { ["VisibilityTimeout"] = "300" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var bodies = Enumerable.Range(0, Count).Select(i => $"heavy-{i:00}").ToHashSet(StringComparer.Ordinal);
        var ordered = bodies.Order(StringComparer.Ordinal).ToList();
        for (var start = 0; start < Count; start += 10)
        {
            var sent = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
            {
                QueueUrl = url,
                Entries = [.. ordered.Skip(start).Take(10).Select((body, j) => new SendMessageBatchRequestEntry
                {
                    Id = $"e{j}", MessageBody = body, MessageGroupId = Tenant,
                })],
            });
            Ensure((sent.Failed ?? []).Count == 0,
                $"SendMessageBatch refused entries: [{string.Join(", ", (sent.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}]");
            Ensure((sent.Successful ?? []).Count == 10,
                $"SendMessageBatch accepted {(sent.Successful ?? []).Count} of 10 entries");
        }

        // Every message stays in flight (300 s visibility), so the tenant's in-flight count keeps
        // climbing past the threshold while the remaining backlog is still requested.
        var received = new Dictionary<string, string?>(StringComparer.Ordinal);
        var receives = 0;
        while (received.Count < Count && receives < MaxReceives)
        {
            receives++;
            var page = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 2,
                MessageSystemAttributeNames = ["MessageGroupId"],
            })).Messages ?? [];
            foreach (var m in page)
            {
                Ensure(!received.ContainsKey(m.Body),
                    $"message '{m.Body}' was delivered twice while still inside its visibility timeout");
                received[m.Body] = m.Attributes?.GetValueOrDefault("MessageGroupId");
            }
        }

        Ensure(received.Keys.ToHashSet().SetEquals(bodies),
            $"after {receives} receives the sole tenant's backlog delivered {received.Count} of " +
            $"{Count} messages; missing [{string.Join(", ", bodies.Except(received.Keys).Order(StringComparer.Ordinal))}]");
        var groups = received.Values.ToHashSet();
        Ensure(groups.SetEquals([Tenant]), $"received messages carried MessageGroupId values {{{string.Join(", ", groups)}}}");

        var deadline = FidelityTime.StartNew();
        var limit = TimeSpan.FromSeconds(Math.Min(60.0, ctx.TimeLeftSeconds - 20));
        var want = ("0", Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var counters = await Counters(sqs, url);
        while (counters != want && deadline.Elapsed < limit)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            counters = await Counters(sqs, url);
        }

        Ensure(counters == want,
            $"(visible, in flight) counters read {counters}; expected ('0', '{Count}') with the " +
            "whole backlog received and none deleted");
    }

    private static async Task<(string, string)> Counters(AmazonSQSClient sqs, string url)
    {
        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes;
        return (attrs["ApproximateNumberOfMessages"], attrs["ApproximateNumberOfMessagesNotVisible"]);
    }
}
