// Translated from behavioral/sqs/check_fifo_queue_attribute_in_upper_case_creates_an_ordered_fifo_queue.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-queue-attribute-in-upper-case-creates-an-ordered-fifo-queue</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoQueueAttributeInUpperCaseCreatesAnOrderedFifoQueue
{
    private const string Check = "fifo-queue-attribute-in-upper-case-creates-an-ordered-fifo-queue";

    /// <summary>
    /// CreateQueue reads FifoQueue=TRUE as true: the queue reports FifoQueue true, refuses a send
    /// without MessageGroupId, and hands a group's messages back in send order.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_CreateQueue.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-queue-attribute-in-upper-case-creates-an-ordered-fifo-queue")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-fqupper-") + ".fifo";
        var url = await Create(ctx, sqs, name, Check, new() { ["FifoQueue"] = "TRUE" });
        Ensure(FullMatch($"https://[^/]+/{ctx.Account}/{Regex.Escape(name)}", url),
            $"CreateQueue returned QueueUrl '{url}', not the account and queue name path");

        var resolved = (await sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name })).QueueUrl;
        Ensure(resolved == url, $"GetQueueUrl gave '{resolved}', CreateQueue gave '{url}'");
        var attrs = await Attributes(sqs, url, "All");
        Ensure(attrs.GetValueOrDefault("FifoQueue") == "true", $"FifoQueue reads back as '{attrs.GetValueOrDefault("FifoQueue")}'");
        Ensure(attrs.GetValueOrDefault("ContentBasedDeduplication") == "false",
            $"ContentBasedDeduplication reads back as '{attrs.GetValueOrDefault("ContentBasedDeduplication")}'");

        var got = await SqsFidelity.Refusal(() => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "no-group", MessageDeduplicationId = "d-none",
        }));
        Ensure(got == ("MissingParameter", "The request must contain the parameter MessageGroupId."), $"a send without MessageGroupId gave {got}");

        var bodies = Enumerable.Range(0, 4).Select(i => $"ordered-{i}").ToList();
        List<BigInteger> sentSeq = [];
        for (var i = 0; i < bodies.Count; i++)
        {
            var r = await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = bodies[i], MessageGroupId = "g1", MessageDeduplicationId = $"d-{i}",
            });
            Ensure(FullMatch("[0-9]+", r.SequenceNumber), $"send {i} returned '{r.SequenceNumber}'");
            sentSeq.Add(BigInteger.Parse(r.SequenceNumber, CultureInfo.InvariantCulture));
        }

        Ensure(sentSeq.SequenceEqual(sentSeq.Distinct().Order()), $"send sequence numbers were {Py.Repr(sentSeq)}");

        var received = await DrainInOrder(sqs, url, bodies.Count, Budget(ctx, 5.0, 60.0, 30));
        Ensure(received.Select(m => m.Body).SequenceEqual(bodies), $"the group came back as {Bodies(received)}, sent {SqsFidelity.Repr(bodies)}");
        var groups = received.Select(m => m.Attributes?.GetValueOrDefault("MessageGroupId")).ToHashSet();
        Ensure(groups.SetEquals(["g1"]), $"received messages carried MessageGroupId {SqsFidelity.Repr(groups)}");
        Ensure(received.Select(m => BigInteger.Parse(m.Attributes["SequenceNumber"], CultureInfo.InvariantCulture)).SequenceEqual(sentSeq),
            $"received sequence numbers {SqsFidelity.Repr(received.Select(m => m.Attributes.GetValueOrDefault("SequenceNumber")))} " +
            $"differ from the sent ones {Py.Repr(sentSeq)}");
    }

    /// <summary>Receive and delete until <paramref name="want"/> messages arrived, keeping arrival order.</summary>
    private static async Task<List<Message>> DrainInOrder(AmazonSQSClient sqs, string url, int want, double budgetS)
    {
        List<Message> got = [];
        HashSet<string> seen = [];
        var clock = FidelityTime.StartNew();
        while (got.Count < want && clock.Elapsed.TotalSeconds < budgetS)
        {
            foreach (var m in await Receive(sqs, url, max: 10, wait: 2, visibility: 60, system: ["MessageGroupId", "SequenceNumber"]))
            {
                if (seen.Add(m.MessageId))
                {
                    got.Add(m);
                }

                await Delete(sqs, url, m);
            }
        }

        return got;
    }
}
