// Translated from behavioral/sqs/check_send_message_batch_entry_with_a_miscased_attribute_type_fails_alone_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-batch-entry-with-a-miscased-attribute-type-fails-alone-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SendMessageBatchEntryWithAMiscasedAttributeTypeFailsAloneRejected
{
    private const string Check = "send-message-batch-entry-with-a-miscased-attribute-type-fails-alone-rejected";

    /// <summary>
    /// In SendMessageBatch an entry whose attribute type is 'number' fails on its own with a sender
    /// fault naming the supported prefixes, while its neighbours typed 'Number' are sent and delivered.
    /// The failed entry is looked for until a corrected twin sent in a later call has arrived.
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-batch-entry-with-a-miscased-attribute-type-fails-alone-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var qname = FidelityContext.UniqueName("sim2real-behav-batchdt-");
        var url = await Create(ctx, sqs, qname, Check);
        Ensure(url.TrimEnd('/').EndsWith($"/{ctx.Account}/{qname}", StringComparison.Ordinal), $"queue URL '{url}' lacks its name");
        await UntilUsable(sqs, url);

        var reply = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                Entry("first", "entry-first", "Number", "1"),
                Entry("lowercase", "entry-lowercase", "number", "2"),
                Entry("last", "entry-last", "Number", "3"),
            ],
        });

        var ok = (reply.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(ok.SequenceEqual(["first", "last"]), $"successful entry ids were {SqsFidelity.Repr(ok)}, expected ['first', 'last']");
        var failed = (reply.Failed ?? []).Select(f => (f.Id, f.SenderFault, f.Code, f.Message)).ToList();
        (string, bool?, string, string)[] want =
        [
            ("lowercase", true, "InvalidParameterValue",
                "The type of message (user) attribute 'Qty' is invalid. You must use only the " +
                "following supported type prefixes: Binary, Number, String."),
        ];
        Ensure(failed.SequenceEqual(want), $"failed entries were {Py.Repr(failed)}, expected {Py.Repr(want)}");
        var ids = reply.Successful!.Select(e => e.MessageId).ToList();
        Ensure(ids.TrueForAll(v => v.Length == 36), $"successful entries carry odd message ids {SqsFidelity.Repr(ids)}");

        // The same entry, correctly cased, now goes through in a later call.
        var again = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url, Entries = [Entry("lowercase", "entry-corrected", "Number", "2")],
        });
        Ensure((again.Failed ?? []).Count == 0 && (again.Successful ?? []).Select(e => e.Id).SequenceEqual(["lowercase"]),
            $"the corrected entry was not accepted: Failed {SqsFidelity.Repr((again.Failed ?? []).Select(f => f.Message))}");

        var wait = Budget(ctx, 5.0, 60.0, 20.0);
        var clock = FidelityTime.StartNew();
        string[] accepted = ["entry-first", "entry-last", "entry-corrected"];
        var got = new Dictionary<string, string>();
        var emptyPolls = 0;
        // A standard queue has no order: after every accepted body is in, keep long-polling until two
        // receives in a row come back empty, so a stored failed entry still has a chance to surface.
        while (!accepted.All(got.ContainsKey) || emptyPolls < 2)
        {
            Ensure(clock.Elapsed.TotalSeconds < wait, $"accepted entries not all received in {wait:0}s: {Sorted(got.Keys)}");
            var batch = await Receive(sqs, url, max: 10, wait: 2, visibility: 120, attributes: ["Qty"]);
            emptyPolls = batch.Count > 0 ? 0 : emptyPolls + 1;
            foreach (var msg in batch)
            {
                got[msg.Body] = msg.MessageAttributes["Qty"].StringValue;
                await Delete(sqs, url, msg);
            }
        }

        Ensure(!got.ContainsKey("entry-lowercase"), $"the failed entry was delivered: {Py.Repr(got)}");
        Ensure(Py.Equal(got, new Dictionary<string, string> { ["entry-first"] = "1", ["entry-last"] = "3", ["entry-corrected"] = "2" }),
            $"delivered bodies and values {Py.Repr(got)}");
    }

    private static SendMessageBatchRequestEntry Entry(string id, string body, string dataType, string value) => new()
    {
        Id = id, MessageBody = body, MessageAttributes = new() { ["Qty"] = new() { DataType = dataType, StringValue = value } },
    };
}
