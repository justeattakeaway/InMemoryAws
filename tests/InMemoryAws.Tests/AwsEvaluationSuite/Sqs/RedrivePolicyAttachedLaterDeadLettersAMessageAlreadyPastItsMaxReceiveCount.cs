// Translated from behavioral/sqs/check_redrive_policy_attached_later_dead_letters_a_message_already_past_its_max_receive_count.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.redrive-policy-attached-later-dead-letters-a-message-already-past-its-max-receive-count</summary>
[Category("AwsEvaluationSuite")]
public sealed class RedrivePolicyAttachedLaterDeadLettersAMessageAlreadyPastItsMaxReceiveCount
{
    private const string Check = "redrive-policy-attached-later-dead-letters-a-message-already-past-its-max-receive-count";
    private const int MaxReceiveCount = 10;
    private const int EarlyReceives = MaxReceiveCount + 1;

    /// <summary>
    /// A RedrivePolicy attached after a message was already received more times than its
    /// maxReceiveCount moves that message to the dead-letter queue on a later receive attempt,
    /// keeping its MessageId and body, and the source queue drains to empty.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-dead-letter-queues.html
    /// </summary>
    [Test]
    [DisplayName("sqs.redrive-policy-attached-later-dead-letters-a-message-already-past-its-max-receive-count")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var stem = FidelityContext.UniqueName("sim2real-behav-latedlq-");
        var dlq = await Create(ctx, sqs, $"{stem}-dlq", Check);
        UrlOk(ctx, dlq, $"{stem}-dlq");
        var src = await Create(ctx, sqs, $"{stem}-src", Check);
        UrlOk(ctx, src, $"{stem}-src");
        var dlqArn = ArnOk(ctx, await SqsFidelity.QueueArn(sqs, dlq), $"{stem}-dlq");

        var body = $"received-before-redrive:{stem}";
        var sentId = IdOk((await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = src, MessageBody = body })).MessageId);

        List<int> counts = [];
        for (var i = 0; i < EarlyReceives * 4 && counts.Count != EarlyReceives; i++)
        {
            foreach (var m in await ReceiveOne(sqs, src, 5))
            {
                Ensure(m.MessageId == sentId, $"the source held an unexpected message '{m.Body}'");
                counts.Add(Count(m));
            }
        }

        Ensure(counts.Count == EarlyReceives, $"only {counts.Count} early receives got the message");
        Ensure(counts[^1] >= EarlyReceives, $"before the redrive policy the receive counts were {Py.Repr(counts)}");

        await SetAttribute(sqs, src, "RedrivePolicy", SqsFidelity.RedrivePolicy(dlqArn, MaxReceiveCount));

        // Until the new policy reaches the reader that serves the message, a source receive may still
        // deliver it; each such delivery already carries a count past maxReceiveCount. A queue that
        // counted receives only from the attach point would deliver it maxReceiveCount more times
        // before moving it, so the post-attach deliveries stay below that. A long poll on the
        // dead-letter queue spaces the source receives out.
        var cap = Budget(ctx, 5.0, 120.0, 60.0);
        var clock = FidelityTime.StartNew();
        List<Message> moved = [];
        List<int> late = [];
        while (moved.Count == 0)
        {
            foreach (var m in await ReceiveOne(sqs, src, 1))
            {
                Ensure(m.MessageId == sentId, $"the source held an unexpected message '{m.Body}'");
                late.Add(Count(m));
            }

            Ensure(late.TrueForAll(c => c > MaxReceiveCount), $"after the redrive policy the source delivered receive counts {Py.Repr(late)}");
            Ensure(late.Count < MaxReceiveCount,
                $"the source delivered the message {late.Count} times after the redrive policy " +
                $"(counts {Py.Repr(late)}) instead of moving it on its earlier receive history");
            moved = await Receive(sqs, dlq, max: 1, wait: 20, system: ["DeadLetterQueueSourceArn"]);
            if (moved.Count == 0 && clock.Elapsed.TotalSeconds > cap)
            {
                throw Fail($"the message was not dead-lettered within {cap:0}s");
            }
        }

        var got = moved[0];
        var srcArn = ArnOk(ctx, await SqsFidelity.QueueArn(sqs, src), $"{stem}-src");
        Ensure((got.MessageId, got.Body) == (sentId, body),
            $"the dead-letter queue holds {(got.MessageId, got.Body)}, expected the source's message {(sentId, body)}");
        Ensure(got.Attributes?.GetValueOrDefault("DeadLetterQueueSourceArn") == srcArn,
            $"the moved message names source '{got.Attributes?.GetValueOrDefault("DeadLetterQueueSourceArn")}'");
        await Delete(sqs, dlq, got);

        clock = FidelityTime.StartNew();
        while (true)
        {
            var leftOver = await SqsFidelity.Counts(sqs, src);
            if (leftOver == ("0", "0"))
            {
                break;
            }

            if (clock.Elapsed.TotalSeconds > 60.0)
            {
                throw Fail($"the source still reports (visible, in flight) {leftOver}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }
    }

    /// <summary>One receive that releases what it takes at once (visibility 0), so it can be taken again.</summary>
    private static Task<List<Message>> ReceiveOne(AmazonSQSClient sqs, string url, int waitS) =>
        Receive(sqs, url, max: 1, wait: waitS, visibility: 0, system: ["ApproximateReceiveCount"]);
}
