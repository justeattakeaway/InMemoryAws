// Translated from behavioral/sqs/check_send_message_batch_entry_with_an_incomplete_attribute_fails_alone_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-batch-entry-with-an-incomplete-attribute-fails-alone-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SendMessageBatchEntryWithAnIncompleteAttributeFailsAloneRejected
{
    private const string Check = "send-message-batch-entry-with-an-incomplete-attribute-fails-alone-rejected";
    private const string Key = "size";

    /// <summary>
    /// A SendMessageBatch entry whose attribute lacks a type, a value or a name fails in Failed
    /// with its own sender-fault message while its well-formed siblings are enqueued; the same
    /// entries with the missing part supplied are all accepted and delivered.
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-batch-entry-with-an-incomplete-attribute-fails-alone-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = await Create(ctx, sqs, FidelityContext.UniqueName("sim2real-batchattr-"), Check);

        (string Ident, string Key, SqsAttributeDict Attr)[] broken =
        [
            ("untyped", Key, new(null, "7")),
            ("valueless", Key, new("Number")),
            ("nameless", "", new("Number", "7")),
        ];
        var brokenIds = broken.Select(b => b.Ident).ToHashSet();
        var wantFailed = new HashSet<(string, string, bool?, string)>
        {
            ("untyped", "InvalidParameterValue", true, $"Message (user) attribute '{Key}' must contain a non-empty attribute type."),
            ("valueless", "InvalidParameterValue", true, $"Message (user) attribute '{Key}' must contain a non-empty value of type 'Number'."),
            ("nameless", "InvalidParameterValue", true, "The request must contain non-empty message (user) attribute names."),
        };
        HashSet<string> good = ["plain-a", "typed-b"];

        List<SendMessageBatchRequestEntry> entries =
        [
            new() { Id = "plain-a", MessageBody = "first-plain-a" },
            Entry("typed-b", "first-typed-b", Key, new("Number", "3")),
            .. broken.Select(b => Entry(b.Ident, $"first-{b.Ident}", b.Key, b.Attr)),
        ];
        var first = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = entries });
        var failed = (first.Failed ?? []).Select(f => (f.Id, f.Code, f.SenderFault, f.Message)).ToHashSet();
        Ensure(failed.SetEquals(wantFailed), $"Failed entries were {Py.Repr(failed)}, expected {Py.Repr(wantFailed)}");
        var okIds = (first.Successful ?? []).Select(s => s.Id).ToHashSet();
        Ensure(okIds.SetEquals(good), $"Successful ids were {Sorted(okIds)}, expected {Sorted(good)}");

        var firstBodies = await Collect(ctx, sqs, url, good.Select(i => $"first-{i}").ToHashSet());
        var leaked = firstBodies.Where(b => brokenIds.Contains(b["first-".Length..])).ToList();
        Ensure(leaked.Count == 0, $"failed entries were enqueued: {Sorted(leaked)}");

        var retry = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url, Entries = broken.Select(b => Entry(b.Ident, $"second-{b.Ident}", Key, new("Number", "7"))).ToList(),
        });
        Ensure((retry.Failed ?? []).Count == 0,
            $"the completed entries still failed: {SqsFidelity.Repr((retry.Failed ?? []).Select(f => f.Message))}");
        var retried = (retry.Successful ?? []).Select(s => s.Id).ToHashSet();
        Ensure(retried.SetEquals(brokenIds), $"Successful ids were {Sorted(retried)}, expected {Sorted(brokenIds)}");
        await Collect(ctx, sqs, url, brokenIds.Select(i => $"second-{i}").ToHashSet());
    }

    private static SendMessageBatchRequestEntry Entry(string ident, string body, string key, SqsAttributeDict attr) => new()
    {
        Id = ident, MessageBody = body, MessageAttributes = new() { [key] = attr.ToMessageAttribute() },
    };

    /// <summary>
    /// Bodies received (deleting each) until every one of <paramref name="wanted"/> has arrived and two
    /// long polls in a row then find the queue empty, so nothing enqueued beside them goes unseen.
    /// </summary>
    private static async Task<HashSet<string>> Collect(FidelityContext ctx, AmazonSQSClient sqs, string url, HashSet<string> wanted)
    {
        var budget = Budget(ctx, 5.0, 60.0, 20.0);
        var clock = FidelityTime.StartNew();
        HashSet<string> seen = [];
        var emptyPolls = 0;
        while (!wanted.IsSubsetOf(seen) || emptyPolls < 2)
        {
            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"the queue was not drained before the deadline; missing {Sorted(wanted.Except(seen))}, received {Sorted(seen)}");
            }

            var page = await Receive(sqs, url, max: 10, wait: 2, visibility: 120);
            emptyPolls = page.Count > 0 ? 0 : emptyPolls + 1;
            foreach (var m in page)
            {
                seen.Add(m.Body);
                await Delete(sqs, url, m);
            }
        }

        return seen;
    }
}
