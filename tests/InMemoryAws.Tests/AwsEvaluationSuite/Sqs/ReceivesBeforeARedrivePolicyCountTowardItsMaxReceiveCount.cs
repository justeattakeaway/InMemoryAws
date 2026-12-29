// Translated from behavioral/sqs/check_receives_before_a_redrive_policy_count_toward_its_max_receive_count.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json;
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.receives-before-a-redrive-policy-count-toward-its-max-receive-count</summary>
[Category("AwsEvaluationSuite")]
[Category("TimeBased")]
public sealed class ReceivesBeforeARedrivePolicyCountTowardItsMaxReceiveCount
{
    private const string Check = "receives-before-a-redrive-policy-count-toward-its-max-receive-count";
    private const int MaxReceives = 3;

    // Longer than the up to 60 seconds an attribute change takes to reach every SQS host, so the held
    // delivery returns only once the redrive policy applies on every receive path.
    private const int HoldS = 75;

    /// <summary>
    /// Receives made before a queue has a redrive policy count toward its maxReceiveCount: an
    /// already exhausted message moves to the dead-letter queue on its next receive and is never
    /// delivered again, while a message sent after the policy is delivered maxReceiveCount times first.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-dead-letter-queues.html
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SetQueueAttributes.html
    /// </summary>
    [Test]
    [DisplayName("sqs.receives-before-a-redrive-policy-count-toward-its-max-receive-count")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var (dlqUrl, dlqArn) = await Queue(ctx, sqs, "sim2real-sqs-late-dlq-");
        var (srcUrl, srcArn) = await Queue(ctx, sqs, "sim2real-sqs-late-src-");

        const string earlyBody = $"{Check} early";
        var earlyId = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = srcUrl, MessageBody = earlyBody })).MessageId;
        Ensure(FullMatch(Uuid, earlyId), $"SendMessage returned MessageId '{earlyId}'");

        // No redrive policy yet: release each delivery at once until the message has been delivered
        // one time short of the limit, then hold the next delivery in flight.
        var highest = 0;
        var budget = Budget(ctx, 5.0, 60.0, 60.0);
        var clock = FidelityTime.StartNew();
        var attempts = 0;
        while (highest < MaxReceives - 1 && attempts < 10 && clock.Elapsed.TotalSeconds < budget)
        {
            attempts++;
            // One message per call: a released message can come back within the same long poll.
            foreach (var msg in await Take(sqs, srcUrl, 0, most: 1))
            {
                Ensure(msg.MessageId == earlyId, $"the source held an unknown message '{msg.Body}'");
                highest = Math.Max(highest, Count(msg));
            }
        }

        Ensure(highest == MaxReceives - 1,
            $"before any redrive policy the message reached receive count {highest}, " +
            $"expected {MaxReceives - 1} after releasing each delivery");
        var held = await Take(sqs, srcUrl, HoldS, most: 1);
        Ensure(held.Select(m => m.MessageId).SequenceEqual([earlyId]), $"the receive that holds the message returned {Bodies(held)}");
        var heldCount = Count(held[0]);
        Ensure(heldCount == MaxReceives, $"the held delivery carried receive count {heldCount}, expected {MaxReceives}");
        var handle = held[0].ReceiptHandle;
        Ensure(!string.IsNullOrEmpty(handle), $"the held delivery carried handle '{handle}'");
        var heldAt = FidelityTime.StartNew();

        await SetAttribute(sqs, srcUrl, "RedrivePolicy", SqsFidelity.RedrivePolicy(dlqArn, MaxReceives));
        await PolicyReadsBack(ctx, sqs, srcUrl, dlqArn);

        // Control: a message sent under the policy is delivered maxReceiveCount times, then moved.
        // It also shows the policy is in force on the receive path before the early message returns.
        const string lateBody = $"{Check} late";
        var lateId = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = srcUrl, MessageBody = lateBody })).MessageId;
        Ensure(FullMatch(Uuid, lateId) && lateId != earlyId, $"SendMessage returned MessageId '{lateId}' for the control");
        SortedSet<int> lateCounts = [];
        Message? lateMoved = null;
        budget = Budget(ctx, 5.0, 120.0, 60.0);
        clock = FidelityTime.StartNew();
        attempts = 0;
        while (lateMoved is null && attempts < 15 && clock.Elapsed.TotalSeconds < budget)
        {
            attempts++;
            lateCounts.UnionWith((await Take(sqs, srcUrl, 0)).Where(m => m.MessageId == lateId).Select(Count));
            foreach (var msg in await Take(sqs, dlqUrl, 30))
            {
                Ensure(msg.MessageId == lateId, $"the dead-letter queue held '{msg.Body}' while the early message was in flight");
                await Delete(sqs, dlqUrl, msg);
                lateMoved = msg;
            }
        }

        Ensure(lateMoved is not null,
            "the message sent under the policy never reached the dead-letter queue; " +
            $"its deliveries carried receive counts {Py.Repr(lateCounts)}");
        Ensure(lateMoved.Body == lateBody, $"the moved control body was '{lateMoved.Body}'");
        Ensure(lateCounts.Count > 0 && lateCounts.Min == 1 && lateCounts.Max >= MaxReceives,
            $"the control was moved after deliveries with receive counts {Py.Repr(lateCounts)}; " +
            $"expected 1 through at least {MaxReceives}");

        // The held delivery's visibility timeout expires: its earlier receives already reach the
        // limit, so its next receive moves it to the dead-letter queue instead of delivering it.
        List<Message> redelivered = [];
        Message? earlyMoved = null;
        budget = Budget(ctx, 5.0, HoldS + 120.0, 60.0);
        clock = FidelityTime.StartNew();
        attempts = 0;
        while (earlyMoved is null && attempts < 80 && clock.Elapsed.TotalSeconds < budget)
        {
            attempts++;
            redelivered.AddRange((await Take(sqs, srcUrl, 0)).Where(m => m.MessageId == earlyId));
            foreach (var msg in await Take(sqs, dlqUrl, 30))
            {
                await Delete(sqs, dlqUrl, msg);
                if (msg.MessageId == earlyId)
                {
                    earlyMoved = msg;
                }
            }
        }

        Ensure(earlyMoved is not null,
            "the early message never reached the dead-letter queue; the source delivered " +
            $"it {redelivered.Count} time(s) after its visibility timeout");
        Ensure(heldAt.Elapsed.TotalSeconds >= HoldS - 5,
            "the held message reached the dead-letter queue before its visibility timeout expired");
        Ensure(redelivered.Count == 0,
            $"the early message had already been received {MaxReceives} times, yet the source " +
            $"delivered it again with receive counts {Py.Repr(redelivered.Select(Count).ToList())}");
        Ensure(earlyMoved.Body == earlyBody, $"the moved body was '{earlyMoved.Body}'");
        var source = earlyMoved.Attributes.GetValueOrDefault("DeadLetterQueueSourceArn");
        Ensure(source == srcArn, $"the moved message names source '{source}', expected the source queue's own ARN");
    }

    /// <summary>A fresh tagged queue whose delete is registered at once; (url, arn), each checked.</summary>
    private static async Task<(string Url, string Arn)> Queue(FidelityContext ctx, AmazonSQSClient sqs, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => DeleteAndConfirm(ctx, sqs, url));
        Ensure(url.EndsWith($"/{name}", StringComparison.Ordinal), $"CreateQueue returned URL '{url}', not ending in /{name}");
        var arn = await SqsFidelity.QueueArn(sqs, url);
        Ensure(FullMatch($"arn:[^:]+:sqs:{Regex.Escape(ctx.Region)}:{Regex.Escape(ctx.Account)}:{Regex.Escape(name)}", arn),
            $"the queue '{name}' reported QueueArn '{arn}'");
        return (url, arn);
    }

    /// <summary>Delete the queue, then poll until GetQueueAttributes reports it does not exist.</summary>
    private static async Task DeleteAndConfirm(FidelityContext ctx, AmazonSQSClient sqs, string url)
    {
        await SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), Gone)();
        var budget = Budget(ctx, 5.0, 90.0, 60.0);
        var clock = FidelityTime.StartNew();
        while (clock.Elapsed.TotalSeconds < budget)
        {
            var error = await FidelityContext.CaptureError(() => Attributes(sqs, url, "QueueArn"));
            if (error is not null)
            {
                if (error.Code == Gone)
                {
                    return;
                }

                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"the deleted queue '{url}' still answered GetQueueAttributes");
    }

    /// <summary>One long-polled receive carrying each message's receive count and source queue.</summary>
    private static Task<List<Message>> Take(AmazonSQSClient sqs, string url, int visibilityS, int most = 10) =>
        Receive(sqs, url, max: most, wait: 2, visibility: visibilityS, system: ["ApproximateReceiveCount", "DeadLetterQueueSourceArn"]);

    /// <summary>Poll GetQueueAttributes until the source queue reports the redrive policy just set.</summary>
    private static async Task PolicyReadsBack(FidelityContext ctx, AmazonSQSClient sqs, string url, string dlqArn)
    {
        var budget = Budget(ctx, 5.0, 60.0, 60.0);
        var clock = FidelityTime.StartNew();
        string? raw = null;
        while (clock.Elapsed.TotalSeconds < budget)
        {
            raw = (await Attributes(sqs, url, "RedrivePolicy")).GetValueOrDefault("RedrivePolicy");
            if (!string.IsNullOrEmpty(raw))
            {
                using var seen = JsonDocument.Parse(raw);
                if (seen.RootElement.TryGetProperty("deadLetterTargetArn", out var target) && target.GetString() == dlqArn
                    && seen.RootElement.TryGetProperty("maxReceiveCount", out var count) && Int(count.ToString()) == MaxReceives)
                {
                    return;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"the source queue's RedrivePolicy read {raw}, never {SqsFidelity.RedrivePolicy(dlqArn, MaxReceives)}");
    }
}
