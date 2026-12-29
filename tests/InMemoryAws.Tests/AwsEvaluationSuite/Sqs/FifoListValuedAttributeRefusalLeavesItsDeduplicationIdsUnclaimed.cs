// Translated from behavioral/sqs/check_fifo_list_valued_attribute_refusal_leaves_its_deduplication_ids_unclaimed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-list-valued-attribute-refusal-leaves-its-deduplication-ids-unclaimed</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoListValuedAttributeRefusalLeavesItsDeduplicationIdsUnclaimed
{
    private const string Check = "fifo-list-valued-attribute-refusal-leaves-its-deduplication-ids-unclaimed";
    private const string GroupId = "ledger";
    private static readonly SqsAttributeDict Listed = new("String", "north", StringListValues: ["north"]);
    private static readonly SqsAttributeDict Scalar = new("String", "north");

    /// <summary>
    /// A FIFO send or batch refused with UnsupportedOperation for list-valued attributes claims none
    /// of its deduplication ids: the same ids sent again with scalar values are each enqueued once, in
    /// order, while an id an accepted send used stays deduplicated.
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-list-valued-attribute-refusal-leaves-its-deduplication-ids-unclaimed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-fifolist-") + ".fifo";
        var url = await Create(ctx, sqs, name, Check, new() { ["FifoQueue"] = "true" });
        Ensure(FullMatch($@"https://\S+/{ctx.Account}/{Regex.Escape(name)}", url),
            $"CreateQueue returned QueueUrl '{url}', expected one ending /{ctx.Account}/{name}");

        Task<SendMessageResponse> Send(string body, string dedup, SqsAttributeDict attr) => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = body, MessageGroupId = GroupId, MessageDeduplicationId = dedup,
            MessageAttributes = new() { ["region"] = attr.ToMessageAttribute() },
        });

        static SendMessageBatchRequestEntry Entry(string eid, string body, string dedup, SqsAttributeDict attr) => new()
        {
            Id = eid, MessageBody = body, MessageGroupId = GroupId, MessageDeduplicationId = dedup,
            MessageAttributes = new() { ["region"] = attr.ToMessageAttribute() },
        };

        var first = await Send("first accepted", "dedup-zero", Scalar);
        Ensure(FullMatch(Uuid, first.MessageId), $"the first accepted send answered MessageId '{first.MessageId}', expected a UUID");
        await Send("repeat of an accepted id", "dedup-zero", Scalar);

        var single = await SqsFidelity.Refusal(() => Send("refused single", "dedup-one", Listed));
        Ensure(single == ("AWS.SimpleQueueService.UnsupportedOperation",
                "Message attribute list values in SendMessage operation are not supported."),
            $"a FIFO SendMessage with StringListValues answered {single}");

        var batch = await SqsFidelity.Refusal(() => sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries = [Entry("scalar", "refused batch scalar", "dedup-two", Scalar), Entry("listed", "refused batch listed", "dedup-three", Listed)],
        }));
        Ensure(batch == ("AWS.SimpleQueueService.UnsupportedOperation",
                "Message attribute list values in SendMessageBatch operation are not supported."),
            $"a FIFO SendMessageBatch with one list-valued entry answered {batch}");

        var retried = await Send("second accepted", "dedup-one", Scalar);
        Ensure(FullMatch(Uuid, retried.MessageId),
            $"the scalar resend of the refused id answered MessageId '{retried.MessageId}', expected a UUID");
        Ensure(retried.MessageId != first.MessageId,
            "the scalar resend of the refused id was answered with the first message's MessageId");
        var sent = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries = [Entry("scalar", "third accepted", "dedup-two", Scalar), Entry("listed", "fourth accepted", "dedup-three", Scalar)],
        });
        var ok = (sent.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(ok.SequenceEqual(["listed", "scalar"]), $"the scalar resend of the refused batch answered {SqsFidelity.Repr(ok)}");
        Ensure((sent.Failed ?? []).Count == 0,
            $"the scalar resend of the refused batch failed {SqsFidelity.Repr((sent.Failed ?? []).Select(f => f.Id))}");

        var bodies = await Drain(sqs, url, 4, 90.0);
        Ensure(bodies.SequenceEqual(["first accepted", "second accepted", "third accepted", "fourth accepted"]),
            $"the group delivered {SqsFidelity.Repr(bodies)}; each refused id resent once must arrive once, in send " +
            "order, and the repeat of the accepted id not at all");
    }

    /// <summary>Bodies of the group in delivery order, deleting each, until <paramref name="want"/> arrived and a poll is empty.</summary>
    private static async Task<List<string>> Drain(AmazonSQSClient sqs, string url, int want, double deadlineS)
    {
        List<string> bodies = [];
        var clock = FidelityTime.StartNew();
        while (clock.Elapsed.TotalSeconds < deadlineS)
        {
            var got = await Receive(sqs, url, max: 10, wait: 2, visibility: 120, attributes: ["All"]);
            foreach (var msg in got)
            {
                var attrs = (msg.MessageAttributes ?? []).ToDictionary(a => a.Key, a => SqsAttributeDict.View(a.Value));
                Ensure(Py.Equal(attrs, new Dictionary<string, object?> { ["region"] = Scalar.View() }),
                    $"'{msg.Body}' arrived with attributes {Py.Repr(attrs)}");
                bodies.Add(msg.Body);
                await Delete(sqs, url, msg);
            }

            if (got.Count == 0 && bodies.Count >= want)
            {
                return bodies;
            }
        }

        throw Fail($"after {deadlineS}s the group had delivered only {SqsFidelity.Repr(bodies)}");
    }
}
