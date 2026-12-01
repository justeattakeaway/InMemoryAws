// Translated from behavioral/sns/check_publish_batch_malformed_group_id_on_a_standard_topic_fails_only_its_entry.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.publish-batch-malformed-group-id-on-a-standard-topic-fails-only-its-entry</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishBatchMalformedGroupIdOnAStandardTopicFailsOnlyItsEntry
{
    private const string Scope = "sns-std-group-entry";

    private const string GroupRule = "Invalid parameter: The MessageGroupId parameter can only include alphanumeric " +
                                     "and punctuation characters. 1 to 128 in length";

    /// <summary>
    /// On a standard topic a PublishBatch entry whose MessageGroupId holds a space, or runs to 129
    /// characters, fails alone in Failed, while siblings with 1- and 128-character group ids deliver.
    /// </summary>
    [Test]
    [DisplayName("sns.publish-batch-malformed-group-id-on-a-standard-topic-fails-only-its-entry")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-grpt-", Scope);
        var qu = await SubscribedQueue(ctx, topicArn, "sim2real-grpq-", Scope);

        var stem = FidelityContext.UniqueName("sim2real-grp-");
        var longest = (stem + "-" + new string('g', 128))[..128];
        List<PublishBatchRequestEntry> entries =
        [
            new() { Id = "short", Message = $"{stem} short", MessageGroupId = "g" },
            new() { Id = "spaced", Message = $"{stem} spaced", MessageGroupId = "two words" },
            new() { Id = "longest", Message = $"{stem} longest", MessageGroupId = longest },
            new() { Id = "too-long", Message = $"{stem} too-long", MessageGroupId = longest + "g" },
        ];
        var reply = await sns.PublishBatchAsync(new PublishBatchRequest { TopicArn = topicArn, PublishBatchRequestEntries = entries });
        var failed = Rows(reply.Failed).OrderBy(r => (string?)r["Id"], StringComparer.Ordinal).ToList();
        var want = new[] { "spaced", "too-long" }.Select(i => Row(i, "InvalidParameter", GroupRule)).ToList();
        Ensure(Py.Equal(failed, want), $"expected Failed rows {Py.Repr(want)}, got {Py.Repr(failed)}");
        var ok = (reply.Successful ?? []).ToDictionary(r => r.Id, r => r.MessageId);
        Ensure(ok.Keys.Order(StringComparer.Ordinal).SequenceEqual(["longest", "short"]),
            $"expected the 1- and 128-character group ids accepted, got {Py.Repr(Rows(reply.Successful))}");
        var misshapen = ok.Where(e => !LowercaseUuid.IsMatch(e.Value)).Select(e => e.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(misshapen.Count == 0, $"accepted entries {Py.Repr(misshapen)} carry a MessageId that is not a UUID");
        Ensure(ok.Values.Distinct().Count() == 2, "the two accepted entries share one MessageId");

        // Both accepted entries arriving is the control; the refused two must stay absent after it.
        var got = new List<JsonObject>();
        var tStart = FidelityTime.StartNew();
        while (!ok.Values.All(id => got.Any(g => Get(g, "MessageId") == id)))
        {
            Ensure(tStart.Elapsed < TimeSpan.FromSeconds(120),
                $"accepted entries missing after 120 s; queue held {Py.Repr(got.Select(g => Get(g, "Message")).ToList())}");
            got.AddRange(await Envelopes(ctx, qu));
        }

        var elapsed = tStart.Elapsed.TotalSeconds;
        var until = FidelityTime.StartNew();
        while (until.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * elapsed)))
        {
            got.AddRange(await Envelopes(ctx, qu));
        }

        var bodies = got.Select(g => Get(g, "Message")).Distinct().Order(StringComparer.Ordinal).ToList();
        Ensure(bodies.SequenceEqual([$"{stem} longest", $"{stem} short"]),
            $"only the accepted entries should be delivered; the queue received {Py.Repr(bodies)}");
        // Each receipt was deleted, so a refused entry delivered later would remain in the count.
        var left = await Backlog(ctx, qu);
        var total = int.Parse(left.Visible, System.Globalization.CultureInfo.InvariantCulture) + int.Parse(left.NotVisible, System.Globalization.CultureInfo.InvariantCulture);
        Ensure(total == 0, $"the queue still counts {total} messages, expected none");
    }
}
