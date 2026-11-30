// Translated from behavioral/sns/check_publish_batch_dedup_id_on_a_standard_topic_fails_only_its_entry_while_publish_refuses_the_call.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.publish-batch-dedup-id-on-a-standard-topic-fails-only-its-entry-while-publish-refuses-the-call</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishBatchDedupIdOnAStandardTopicFailsOnlyItsEntryWhilePublishRefusesTheCall
{
    private const string Kind = "sns-std-dedup-entry";

    private const string DedupMessage = "Invalid parameter: MessageDeduplicationId Reason: The request includes " +
                                        "MessageDeduplicationId parameter that is not valid for this topic type";

    /// <summary>
    /// On a standard topic, Publish with a MessageDeduplicationId is refused outright while the
    /// same call without it delivers; in PublishBatch that entry is reported in Failed and its sibling
    /// delivers.
    /// </summary>
    [Test]
    [DisplayName("sns.publish-batch-dedup-id-on-a-standard-topic-fails-only-its-entry-while-publish-refuses-the-call")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-dedupt-", Kind);
        var url = await SubscribedQueue(ctx, topicArn, "sim2real-dedupq-", Kind);

        var tag = FidelityContext.UniqueName("sim2real-dedup-");
        var (singleBody, plainBody, batchedBody) = ($"{tag} single", $"{tag} plain", $"{tag} batched");
        var directBody = $"{tag} direct";

        var directId = (await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = directBody })).MessageId;
        Ensure(LowercaseUuid.IsMatch(directId),
            "Publish without a MessageDeduplicationId returned a MessageId of length " +
            $"{directId.Length} that is not a lowercase UUID");
        var got = await Refusal(() => sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = singleBody, MessageDeduplicationId = $"{tag}-one",
        }));
        Ensure(got == ("InvalidParameter", DedupMessage), $"Publish with a MessageDeduplicationId on a standard topic gave {Py.Repr(got)}");

        var result = await sns.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = topicArn,
            PublishBatchRequestEntries =
            [
                new() { Id = "plain", Message = plainBody },
                new() { Id = "with-dedup", Message = batchedBody, MessageDeduplicationId = $"{tag}-two" },
            ],
        });
        Ensure(Py.Equal(Rows(result.Failed), new[] { Row("with-dedup", "InvalidParameter", DedupMessage) }),
            "expected one Failed row for the entry carrying a MessageDeduplicationId, " +
            $"got {Py.Repr(Rows(result.Failed))}");
        Ensure((result.Successful ?? []).Select(r => r.Id).SequenceEqual(["plain"]),
            $"expected the plain entry alone in Successful, got {Py.Repr(Rows(result.Successful))}");
        var plainId = result.Successful![0].MessageId;
        Ensure(LowercaseUuid.IsMatch(plainId), $"the plain batch entry's MessageId (length {plainId.Length}) is not a lowercase UUID");
        Ensure(plainId != directId, "the batch entry and the direct Publish share one MessageId");

        // Both accepted messages arriving is the control; neither refused message may follow them.
        var arrived = new List<JsonObject>();
        var t0 = FidelityTime.StartNew();
        while (!new[] { directId, plainId }.All(id => arrived.Any(a => Get(a, "MessageId") == id)))
        {
            Ensure(t0.Elapsed < TimeSpan.FromSeconds(120), $"the accepted messages did not both arrive within 120 s; queue held {Py.Repr(arrived.Select(a => a.ToJsonString()).ToList())}");
            arrived.AddRange(await Envelopes(ctx, url));
        }

        var lag = t0.Elapsed.TotalSeconds;
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * lag)))
        {
            arrived.AddRange(await Envelopes(ctx, url));
        }

        var bodies = arrived.Select(a => (Get(a, "MessageId"), Get(a, "Message"))).Distinct()
            .OrderBy(p => p.Item1, StringComparer.Ordinal).ThenBy(p => p.Item2, StringComparer.Ordinal).ToList();
        var expected = new[] { (directId, directBody), (plainId, plainBody) }.Distinct()
            .OrderBy(p => p.Item1, StringComparer.Ordinal).ThenBy(p => p.Item2, StringComparer.Ordinal).Select(p => ((string?)p.Item1, (string?)p.Item2)).ToList();
        Ensure(bodies.SequenceEqual(expected),
            $"only {Py.Repr(directBody)} and {Py.Repr(plainBody)} should be delivered, each under its own " +
            $"MessageId; the queue received {Py.Repr(bodies.Select(b => b.Item2).ToList())}");
        // Every receipt was deleted, so a refused message delivered late would still be counted.
        var left = await Backlog(ctx, url);
        Ensure(left == ("0", "0"),
            $"the queue still counts (visible, in flight) = {Py.Repr(left)} after both accepted " +
            "messages were consumed");
    }
}
