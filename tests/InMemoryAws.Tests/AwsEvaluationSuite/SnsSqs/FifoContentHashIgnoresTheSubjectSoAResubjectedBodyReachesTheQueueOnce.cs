// Translated from behavioral/sns__sqs/check_fifo_content_hash_ignores_the_subject_so_a_resubjected_body_reaches_the_queue_once.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-content-hash-ignores-the-subject-so-a-resubjected-body-reaches-the-queue-once</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoContentHashIgnoresTheSubjectSoAResubjectedBodyReachesTheQueueOnce
{
    private const string Check = "fifo-content-hash-ignores-the-subject-so-a-resubjected-body-reaches-the-queue-once";

    /// <summary>
    /// On a FIFO topic with content-based deduplication, a repeat of a body under a new Subject is
    /// a duplicate: the FIFO queue gets one envelope, with the first Subject, then the next body.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/fifo-message-dedup.html
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-content-hash-ignores-the-subject-so-a-resubjected-body-reaches-the-queue-once")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var tname = FidelityContext.UniqueName("sim2real-xsvc-subj-") + ".fifo";
        var topicArn = await TopicNamed(ctx, tname, Check, new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = "true" });
        EnsureFullMatch(ArnPattern(ctx, "sns", tname), topicArn, $"topic ARN {Py.Repr(topicArn)} does not name the topic just created");

        var (url, qarn) = await QueueNamed(ctx, FidelityContext.UniqueName("sim2real-xsvc-subjq-") + ".fifo", Check,
            new() { ["FifoQueue"] = "true", ["VisibilityTimeout"] = "120" },
            arnMessage: a => $"queue ARN {Py.Repr(a)} does not name the queue just created");
        await AllowTopic(ctx, url, qarn, topicArn);
        var sub = await Subscribe(ctx, topicArn, qarn);
        Ensure(sub.StartsWith(topicArn + ":", StringComparison.Ordinal), $"subscription ARN {Py.Repr(sub)} is not under the topic");

        const string body = $$"""{"shipment": "dispatched", "check": "{{Check}}"}""";
        const string followUp = $$"""{"shipment": "delivered", "check": "{{Check}}"}""";
        (string Message, string Subject)[] sends =
        [
            (body, "Shipment dispatched"),
            (body, "Shipment dispatched again"),
            (followUp, "Shipment delivered"),
        ];
        foreach (var (message, subject) in sends)
        {
            await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = message, Subject = subject, MessageGroupId = "parcel" });
        }

        var envelopes = await EnvelopesUntil(ctx, url, followUp);
        var seen = envelopes.Select(e => (Get(e, "Message"), Get(e, "Subject"))).ToList();
        Ensure(seen.SequenceEqual([(body, "Shipment dispatched"), (followUp, "Shipment delivered")]),
            $"the resubjected repeat should be dropped as a duplicate; the queue saw {Py.Repr(seen)}");
        Ensure(envelopes.All(e => Get(e, "TopicArn") == topicArn),
            $"every envelope should name the topic, got {Py.Repr(envelopes.Select(e => Get(e, "TopicArn")))}");
    }

    /// <summary>SNS envelopes received (and deleted) until one carries <paramref name="lastMessage"/>.</summary>
    private static async Task<List<JsonObject>> EnvelopesUntil(FidelityContext ctx, string url, string lastMessage)
    {
        var budget = BoundedWait(ctx, floor: 5.0, cap: 180.0, reserve: 60.0);
        var started = FidelityTime.StartNew();
        var envelopes = new List<JsonObject>();
        while (!envelopes.Any(e => Get(e, "Message") == lastMessage))
        {
            if (started.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"{Py.Repr(lastMessage)} never reached the queue; got [{string.Join(", ", envelopes.Select(ReprJson))}]");
            }

            envelopes.AddRange(await Envelopes(ctx, url, waitSeconds: 2));
        }

        return envelopes;
    }
}
