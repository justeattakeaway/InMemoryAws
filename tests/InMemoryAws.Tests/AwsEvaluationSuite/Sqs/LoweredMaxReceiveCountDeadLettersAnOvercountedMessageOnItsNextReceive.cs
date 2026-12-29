// Translated from behavioral/sqs/check_lowered_max_receive_count_dead_letters_an_overcounted_message_on_its_next_receive.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json;
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.lowered-max-receive-count-dead-letters-an-overcounted-message-on-its-next-receive</summary>
[Category("AwsEvaluationSuite")]
public sealed class LoweredMaxReceiveCountDeadLettersAnOvercountedMessageOnItsNextReceive
{
    private const string Check = "lowered-max-receive-count-dead-letters-an-overcounted-message-on-its-next-receive";
    private const int LooseCount = 1000;
    private const int TightCount = 3;
    private const int PriorReceives = 4;

    /// <summary>
    /// Lowering a live queue's maxReceiveCount below a message's receive count dead-letters it on
    /// its next receive, keeping its MessageId, while a message still under the new count is delivered.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-dead-letter-queues.html
    /// </summary>
    [Test]
    [DisplayName("sqs.lowered-max-receive-count-dead-letters-an-overcounted-message-on-its-next-receive")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var stem = FidelityContext.UniqueName("sim2real-mrc-lower-");
        var (dlqUrl, dlqArn) = await Queue(ctx, sqs, stem + "-dl", []);
        var (srcUrl, _) = await Queue(ctx, sqs, stem + "-src", new() { ["RedrivePolicy"] = SqsFidelity.RedrivePolicy(dlqArn, LooseCount) });

        // The under-count message is received once and held, so the receives below never touch it.
        var underId = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = srcUrl, MessageBody = "under-the-new-count" })).MessageId;
        Ensure(FullMatch(Uuid, underId), $"SendMessage returned MessageId '{underId}', which is not a UUID");
        var held = await TakeOne(sqs, srcUrl, 600, wait: 10);
        Ensure(held.Select(m => m.MessageId).SequenceEqual([underId]),
            $"the first receive returned {Bodies(held)}, expected only 'under-the-new-count'");
        var underHandle = held[0].ReceiptHandle;
        Ensure(!string.IsNullOrEmpty(underHandle), $"ReceiveMessage returned ReceiptHandle '{underHandle}', expected a non-empty string");

        var overId = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = srcUrl, MessageBody = "over-the-new-count" })).MessageId;
        Ensure(FullMatch(Uuid, overId) && overId != underId,
            $"SendMessage returned MessageId '{overId}', expected a UUID distinct from the first message's");
        List<int> counts = [];
        var budget = Budget(ctx, 5.0, 60, 60.0);
        var clock = FidelityTime.StartNew();
        while (counts.Count < PriorReceives)
        {
            var got = await TakeOne(sqs, srcUrl, 0);
            if (got.Count > 0)
            {
                Ensure(got[0].MessageId == overId, $"a receive returned '{got[0].Body}' while only 'over-the-new-count' was visible");
                counts.Add(Count(got[0]));
            }

            Ensure(clock.Elapsed.TotalSeconds < budget, $"only {counts.Count} receives of the message came back");
        }

        Ensure(counts.SequenceEqual(counts.Order()) && counts[^1] > TightCount,
            $"successive receives reported counts {Py.Repr(counts)}, expected a rising run past {TightCount} " +
            $"while maxReceiveCount was {LooseCount}");

        var tight = SqsFidelity.RedrivePolicy(dlqArn, TightCount);
        await SetAttribute(sqs, srcUrl, "RedrivePolicy", tight);
        var stored = (await Attributes(sqs, srcUrl, "RedrivePolicy"))["RedrivePolicy"];
        Ensure(Py.Equal(JsonSerializer.Deserialize<JsonElement>(stored), JsonSerializer.Deserialize<JsonElement>(tight)),
            $"RedrivePolicy reads back {stored}, expected {tight}");

        // The new count can take up to 60 s to apply; until then the message keeps coming back.
        var moved = false;
        budget = Budget(ctx, 5.0, 120, 60.0);
        clock = FidelityTime.StartNew();
        while (!moved)
        {
            var got = await TakeOne(sqs, srcUrl, 0);
            if (got.Count > 0)
            {
                Ensure(got[0].MessageId == overId, $"the source returned '{got[0].Body}', expected only 'over-the-new-count'");
                Ensure(clock.Elapsed.TotalSeconds < budget,
                    "'over-the-new-count' was still delivered from the source at receive count " +
                    $"{got[0].Attributes["ApproximateReceiveCount"]} after maxReceiveCount fell to {TightCount}");
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
            else
            {
                moved = true;
            }
        }

        List<Message> dead = [];
        budget = Budget(ctx, 5.0, 60, 60.0);
        clock = FidelityTime.StartNew();
        while (dead.Count == 0)
        {
            dead = await TakeOne(sqs, dlqUrl, 0);
            Ensure(dead.Count > 0 || clock.Elapsed.TotalSeconds < budget, "the over-count message never reached the DLQ");
        }

        Ensure(dead[0].MessageId == overId && dead[0].Body == "over-the-new-count",
            $"the DLQ holds '{dead[0].Body}', expected 'over-the-new-count' under its original MessageId");

        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = srcUrl, ReceiptHandle = underHandle, VisibilityTimeout = 0 });
        List<Message> again = [];
        budget = Budget(ctx, 5.0, 60, 60.0);
        clock = FidelityTime.StartNew();
        while (again.Count == 0)
        {
            again = await TakeOne(sqs, srcUrl, 300);
            Ensure(again.Count > 0 || clock.Elapsed.TotalSeconds < budget, "the under-count message never came back to the source");
        }

        Ensure(again[0].MessageId == underId, $"the source returned '{again[0].Body}', expected 'under-the-new-count'");
        var second = again[0].Attributes["ApproximateReceiveCount"];
        Ensure(Int(second) is >= 2 and <= TightCount,
            $"the under-count message's second receive reports count '{second}', expected 2 up to maxReceiveCount {TightCount}");
        await Delete(sqs, srcUrl, again[0]);
    }

    /// <summary>Create a tagged queue, register its delete, and return its URL and shape-checked ARN.</summary>
    private static async Task<(string Url, string Arn)> Queue(FidelityContext ctx, AmazonSQSClient sqs, string name, Dictionary<string, string> attributes)
    {
        var url = await Create(ctx, sqs, name, Check, attributes);
        Ensure(url.TrimEnd('/').EndsWith("/" + name, StringComparison.Ordinal),
            $"CreateQueue returned URL '{url}', which does not end in the queue name '{name}'");
        var arn = await SqsFidelity.QueueArn(sqs, url);
        Ensure(FullMatch($"arn:[^:]+:sqs:{Regex.Escape(ctx.Region)}:{ctx.Account}:{Regex.Escape(name)}", arn),
            $"QueueArn '{arn}' is not arn:<partition>:sqs:{ctx.Region}:<this account>:{name}");
        return (url, arn);
    }

    /// <summary>One single-message long poll, with the receive count attribute requested.</summary>
    private static Task<List<Message>> TakeOne(AmazonSQSClient sqs, string url, int visibility, int wait = 2) =>
        Receive(sqs, url, max: 1, visibility: visibility, wait: wait, system: ["ApproximateReceiveCount"]);
}
