// Translated from behavioral/sns/check_publish_batch_entry_subject_over_100_characters_fails_alone_and_its_sibling_is_delivered.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.publish-batch-entry-subject-over-100-characters-fails-alone-and-its-sibling-is-delivered</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishBatchEntrySubjectOver100CharactersFailsAloneAndItsSiblingIsDelivered
{
    private const string Tag = "sns-batch-subject-entry";

    /// <summary>
    /// A PublishBatch entry whose Subject runs to 101 characters is reported in Failed with
    /// InvalidParameter while its 100-character sibling is accepted and delivered with that Subject.
    /// </summary>
    [Test]
    [DisplayName("sns.publish-batch-entry-subject-over-100-characters-fails-alone-and-its-sibling-is-delivered")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-subjt-", Tag);
        var url = await SubscribedQueue(ctx, topicArn, "sim2real-subjq-", Tag);

        var runId = FidelityContext.UniqueName("sim2real-subj-");
        var atLimit = ("Headline " + runId + " " + new string('h', 100))[..100];
        var over = atLimit + "x";
        var (keptBody, droppedBody) = ($"{runId} kept", $"{runId} dropped");

        var resp = await sns.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = topicArn,
            PublishBatchRequestEntries =
            [
                new() { Id = "fits", Message = keptBody, Subject = atLimit },
                new() { Id = "overlong", Message = droppedBody, Subject = over },
            ],
        });
        var failed = Rows(resp.Failed);
        Ensure(Py.Equal(failed, new[] { Row("overlong", "InvalidParameter", "Invalid parameter: Subject") }),
            $"expected one sender-fault InvalidParameter row for the 101-character Subject, got {Py.Repr(failed)}");
        var accepted = resp.Successful ?? [];
        Ensure(accepted.Select(e => e.Id).SequenceEqual(["fits"]), $"expected only the 100-character entry accepted, got {Py.Repr(Rows(accepted))}");
        var messageId = accepted[0].MessageId;
        Ensure(LowercaseUuid.IsMatch(messageId), $"the accepted entry's MessageId (length {messageId.Length}) is not a lowercase UUID");

        // The accepted sibling's delivery is the positive control and sizes the absence window.
        var seen = new List<JsonObject>();
        var start = FidelityTime.StartNew();
        while (!seen.Any(e => Get(e, "MessageId") == messageId))
        {
            Ensure(start.Elapsed < TimeSpan.FromSeconds(120), $"the accepted entry never reached the queue; saw {Py.Repr(seen.Select(e => Get(e, "Message")).ToList())}");
            seen.AddRange(await Envelopes(ctx, url));
        }

        var latency = start.Elapsed.TotalSeconds;
        var delivered = seen.First(e => Get(e, "MessageId") == messageId);
        Ensure((Get(delivered, "Message"), Get(delivered, "Subject")) == (keptBody, atLimit),
            $"delivered envelope carried Message {Py.Repr(Get(delivered, "Message"))} and Subject " +
            $"{Py.Repr(Get(delivered, "Subject"))}; expected {Py.Repr(keptBody)} and the 100-character Subject");

        var window = Math.Max(10.0, 3 * latency);
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(window))
        {
            seen.AddRange(await Envelopes(ctx, url));
        }

        var leaked = seen.Select(e => Get(e, "Message")).Where(m => m == droppedBody).ToList();
        Ensure(leaked.Count == 0, $"the failed entry was delivered anyway: {Py.Repr(leaked)}");
        var ids = seen.Select(e => Get(e, "MessageId")).ToHashSet();
        Ensure(ids.SetEquals([messageId]),
            "expected deliveries of the accepted entry only, got bodies " +
            $"{Py.Repr(seen.Select(e => Get(e, "Message")).Distinct().Order(StringComparer.Ordinal).ToList())}");
        // Nothing read was left behind, so a late delivery of the failed entry would show as depth.
        var depth = await Backlog(ctx, url);
        Ensure(depth == ("0", "0"), $"queue depth (visible, not visible) is ({depth.Visible}, {depth.NotVisible}), expected (0, 0)");
    }
}
