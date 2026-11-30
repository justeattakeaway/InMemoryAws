// Translated from behavioral/sns/check_publish_batch_empty_message_entries_fail_per_entry_even_when_no_entry_succeeds.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.publish-batch-empty-message-entries-fail-per-entry-even-when-no-entry-succeeds</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishBatchEmptyMessageEntriesFailPerEntryEvenWhenNoEntrySucceeds
{
    private const string Mark = "sns-batch-empty-entry";

    private static Dictionary<string, object?> EmptyRow(string entryId) => Row(entryId, "InvalidParameter", "Invalid parameter: Empty message");

    /// <summary>
    /// Empty-Message entries are each reported in PublishBatch's Failed list, and a batch made only
    /// of them still answers with an empty Successful list; only the one non-empty entry is delivered.
    /// </summary>
    [Test]
    [DisplayName("sns.publish-batch-empty-message-entries-fail-per-entry-even-when-no-entry-succeeds")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-emptyt-", Mark);
        var qurl = await SubscribedQueue(ctx, topicArn, "sim2real-emptyq-", Mark);

        var allBad = await sns.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = topicArn,
            PublishBatchRequestEntries = [new() { Id = "blank-a", Message = "" }, new() { Id = "blank-b", Message = "" }],
        });
        // The .NET SDK reads the empty <Successful/> list boto3 hands back as [] as null.
        Ensure((allBad.Successful ?? []).Count == 0,
            $"a batch of only empty messages reported successes: {Py.Repr(Rows(allBad.Successful))}");
        var rows = Rows(allBad.Failed).OrderBy(r => (string?)r["Id"], StringComparer.Ordinal).ToList();
        Ensure(Py.Equal(rows, new[] { EmptyRow("blank-a"), EmptyRow("blank-b") }),
            $"expected an 'Empty message' row for each entry, got {Py.Repr(rows)}");

        var body = FidelityContext.UniqueName("sim2real-empty-body-");
        var mixed = await sns.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = topicArn,
            PublishBatchRequestEntries = [new() { Id = "blank-c", Message = "" }, new() { Id = "filled", Message = body }],
        });
        Ensure(Py.Equal(Rows(mixed.Failed), new[] { EmptyRow("blank-c") }),
            $"expected only the empty entry in Failed, got {Py.Repr(Rows(mixed.Failed))}");
        Ensure((mixed.Successful ?? []).Select(s => s.Id).SequenceEqual(["filled"]),
            $"expected the non-empty entry in Successful, got {Py.Repr(Rows(mixed.Successful))}");
        var filledId = mixed.Successful![0].MessageId;
        Ensure(LowercaseUuid.IsMatch(filledId), $"the non-empty entry's MessageId is not a lowercase UUID (length {filledId.Length})");

        // The non-empty entry's arrival is the control; its latency sizes the window that follows.
        var inbox = new List<JsonObject>();
        var first = FidelityTime.StartNew();
        while (!inbox.Any(n => Get(n, "MessageId") == filledId))
        {
            Ensure(first.Elapsed < TimeSpan.FromSeconds(120), $"the non-empty entry never arrived; the queue held {Py.Repr(inbox.Select(n => n.ToJsonString()).ToList())}");
            inbox.AddRange(await Envelopes(ctx, qurl));
        }

        var waited = first.Elapsed.TotalSeconds;
        var stop = FidelityTime.StartNew();
        while (stop.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * waited)))
        {
            inbox.AddRange(await Envelopes(ctx, qurl));
        }

        var delivered = inbox.Select(n => (Get(n, "MessageId") == filledId, Get(n, "Message"))).Distinct()
            .OrderBy(p => p.Item1).ThenBy(p => p.Item2, StringComparer.Ordinal).ToList();
        Ensure(delivered.SequenceEqual([(true, (string?)body)]), $"expected only the non-empty entry delivered, got {Py.Repr(delivered)}");
        // Received messages were deleted, so the counts expose any empty entry that arrived later.
        var counts = await Backlog(ctx, qurl);
        Ensure(counts == ("0", "0"),
            $"the queue still holds messages: {{'ApproximateNumberOfMessages': {Py.Repr(counts.Visible)}, 'ApproximateNumberOfMessagesNotVisible': {Py.Repr(counts.NotVisible)}}}");
    }
}
