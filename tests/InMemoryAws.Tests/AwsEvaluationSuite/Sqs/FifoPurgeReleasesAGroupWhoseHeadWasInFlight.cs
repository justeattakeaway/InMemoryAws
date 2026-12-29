// Translated from behavioral/sqs/check_fifo_purge_releases_a_group_whose_head_was_in_flight.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-purge-releases-a-group-whose-head-was-in-flight</summary>
[Category("AwsEvaluationSuite")]
[Category("TimeBased")]
public sealed class FifoPurgeReleasesAGroupWhoseHeadWasInFlight
{
    private const string Check = "fifo-purge-releases-a-group-whose-head-was-in-flight";
    private const int HoldS = 900;
    private const int PurgeS = 60;

    /// <summary>
    /// PurgeQueue on a FIFO queue discards a group's in-flight head, so a message sent to that
    /// group after the purge is delivered at once instead of waiting out the head's visibility timeout.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_PurgeQueue.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-purge-releases-a-group-whose-head-was-in-flight")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-fifopurge-") + ".fifo";
        var url = await Create(ctx, sqs, name, Check, new()
        {
            ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true", ["VisibilityTimeout"] = $"{HoldS}",
        });
        Ensure(url.EndsWith($"/{ctx.Account}/{name}", StringComparison.Ordinal), "the queue URL does not end with the account and name");

        const string held = "group head held in flight";
        const string queued = "queued behind the head";
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = held, MessageGroupId = "held" });
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = queued, MessageGroupId = "held" });
        List<Message> taken = [];
        for (var i = 0; i < 3 && taken.Count == 0; i++) // a long poll may rarely answer empty while the message is there
        {
            taken = await Receive(sqs, url, max: 1, wait: 10);
        }

        Ensure(taken.Select(m => m.Body).SequenceEqual([held]), $"the first receive gave {Bodies(taken)}");

        // While the head is in flight its group yields nothing more.
        var blocked = await Receive(sqs, url, max: 10, wait: 2);
        Ensure(blocked.Count == 0, $"the held group yielded {Bodies(blocked)} behind an in-flight head");

        await sqs.PurgeQueueAsync(new PurgeQueueRequest { QueueUrl = url });
        // A message sent while the purge runs may still be deleted by it.
        await FidelityTime.Delay(TimeSpan.FromSeconds(PurgeS));

        const string afterSame = "sent to the purged group";
        const string afterOther = "sent to another group";
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = afterSame, MessageGroupId = "held" });
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = afterOther, MessageGroupId = "other" });
        var seen = await Collect(ctx, sqs, url, [afterSame, afterOther], 60.0);
        Ensure(Py.Equal(seen, new Dictionary<string, string> { [afterSame] = "held", [afterOther] = "other" }),
            $"after the purge the queue delivered {Py.Repr(seen)}; the purged head and the message queued " +
            "behind it must never arrive");
    }

    /// <summary>Receive (and delete) until every body in <paramref name="want"/> arrived; fail naming what is missing.</summary>
    private static async Task<Dictionary<string, string>> Collect(FidelityContext ctx, AmazonSQSClient sqs, string url, HashSet<string> want, double budgetS)
    {
        var seen = new Dictionary<string, string>();
        var budget = Budget(ctx, 5.0, budgetS, 30.0);
        var clock = FidelityTime.StartNew();
        while (!want.IsSubsetOf(seen.Keys))
        {
            foreach (var m in await Receive(sqs, url, max: 10, wait: 5, system: ["MessageGroupId"]))
            {
                seen[m.Body] = m.Attributes["MessageGroupId"];
                await Delete(sqs, url, m);
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"after {budgetS:0}s received {Sorted(seen.Keys)}; still missing {Sorted(want.Except(seen.Keys))}");
            }
        }

        return seen;
    }
}
