// Translated from behavioral/sns__sqs/check_content_based_dedup_switched_off_on_a_fifo_topic_rejects_an_idless_publish_until_switched_back_on.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.content-based-dedup-switched-off-on-a-fifo-topic-rejects-an-idless-publish-until-switched-back-on</summary>
[Category("AwsEvaluationSuite")]
public sealed class ContentBasedDedupSwitchedOffOnAFifoTopicRejectsAnIdlessPublishUntilSwitchedBackOn
{
    private const string Check = "content-based-dedup-switched-off-on-a-fifo-topic-rejects-an-idless-publish-until-switched-back-on";

    private const string Accepted = "<accepted>";

    private static readonly (string? Code, string? Message) NeedsId = (
        "InvalidParameter",
        "Invalid parameter: The topic should either have ContentBasedDeduplication enabled " +
        "or MessageDeduplicationId provided explicitly");

    /// <summary>
    /// A FIFO topic created with ContentBasedDeduplication refuses a publish without a
    /// MessageDeduplicationId once the attribute is set to false, delivers nothing for it, and
    /// accepts id-less publishes again when it is set back to true.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_SetTopicAttributes.html
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/fifo-message-dedup.html
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.content-based-dedup-switched-off-on-a-fifo-topic-rejects-an-idless-publish-until-switched-back-on")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-xsvc-cbdoff-") + ".fifo";
        var topicArn = await TopicNamed(ctx, name, Check, new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = "true" });
        EnsureFullMatch(ArnPattern(ctx, "sns", name), topicArn, $"topic ARN {Py.Repr(topicArn)} does not name the topic just created");

        var (url, queueArn) = await QueueNamed(ctx, FidelityContext.UniqueName("sim2real-xsvc-cbdoffq-") + ".fifo", Check,
            new() { ["FifoQueue"] = "true", ["VisibilityTimeout"] = "120" },
            arnMessage: a => $"queue ARN {Py.Repr(a)} does not name the queue just created");
        await AllowTopic(ctx, url, queueArn, topicArn);
        var subArn = await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });
        Ensure(subArn.StartsWith(topicArn + ":", StringComparison.Ordinal), $"subscription ARN {Py.Repr(subArn)} is not under the topic");

        const string opening = $$"""{"entry": "opening", "check": "{{Check}}"}""";
        var outcome = await PublishOutcome(ctx, topicArn, opening);
        Ensure(outcome.Item1 == Accepted, $"an id-less publish with content dedup on was refused: {Py.Repr(outcome)}");
        Ensure((await BodiesThrough(ctx, url, opening)).SequenceEqual([opening]), "the opening body arrived with others");

        await SetContentDedup(ctx, topicArn, "false");
        var off = await TopicAttributes(ctx, topicArn);
        Ensure(off.GetValueOrDefault("ContentBasedDeduplication") == "false",
            $"ContentBasedDeduplication should read back 'false', got {Py.Repr(off.GetValueOrDefault("ContentBasedDeduplication"))}");
        await UntilOutcome(ctx, topicArn, opening, NeedsId.Code);

        const string refusedBody = $$"""{"entry": "refused", "check": "{{Check}}"}""";
        var got = await PublishOutcome(ctx, topicArn, refusedBody);
        Ensure(got == NeedsId, $"an id-less publish of a new body should be refused, got {Py.Repr(got)}");

        const string explicitBody = $$"""{"entry": "explicit", "check": "{{Check}}"}""";
        await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = explicitBody, MessageGroupId = "ledger", MessageDeduplicationId = "explicit-entry",
        });
        var afterOff = await BodiesThrough(ctx, url, explicitBody);
        Ensure(afterOff.SequenceEqual([explicitBody]),
            $"only the explicitly identified publish should arrive while dedup is off, got {Py.Repr(afterOff)}");

        await SetContentDedup(ctx, topicArn, "true");
        await UntilOutcome(ctx, topicArn, opening, Accepted);
        var again = await PublishOutcome(ctx, topicArn, refusedBody);
        Ensure(again.Item1 == Accepted, $"the once-refused body should be accepted with dedup back on, got {Py.Repr(again)}");
        var afterOn = await BodiesThrough(ctx, url, refusedBody);
        Ensure(afterOn.SequenceEqual([refusedBody]),
            $"with dedup back on, the once-refused body should arrive alone, got {Py.Repr(afterOn)}");
    }

    private static Task SetContentDedup(FidelityContext ctx, string topicArn, string value) =>
        ctx.Sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topicArn, AttributeName = "ContentBasedDeduplication", AttributeValue = value,
        });

    /// <summary>The refusal (code, message) of an id-less publish, or (<see cref="Accepted"/>, sequence number).</summary>
    private static async Task<(string?, string?)> PublishOutcome(FidelityContext ctx, string topicArn, string body)
    {
        var (sent, error) = await FidelityContext.Capture(() => ctx.Sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = body, MessageGroupId = "ledger",
        }));
        return error is not null
            ? (error.Code, error.Message)
            : (Accepted, sent!.SequenceNumber ?? throw Fail("Publish to the FIFO topic returned no SequenceNumber"));
    }

    /// <summary>
    /// Re-publish <paramref name="body"/> until the topic answers code <paramref name="want"/>; a setting
    /// change may land late. The body repeats one already delivered, so each accepted attempt is a
    /// deduplicated no-op.
    /// </summary>
    private static async Task UntilOutcome(FidelityContext ctx, string topicArn, string body, string? want)
    {
        var seen = new List<(string?, string?)>();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var got = await PublishOutcome(ctx, topicArn, body);
            if (got.Item1 == want)
            {
                if (want != Accepted)
                {
                    Ensure(got == NeedsId, $"the id-less publish was refused with {Py.Repr(got)}");
                }

                return;
            }

            seen.Add(got);
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * (attempt + 1), 8.0)));
        }

        throw Fail($"the id-less publish never answered {Py.Repr(want)}; it answered {Py.Repr(seen)}");
    }

    /// <summary>Every body received (and deleted) until <paramref name="lastBody"/> arrives, bounded by the budget.</summary>
    private static async Task<List<string>> BodiesThrough(FidelityContext ctx, string url, string lastBody)
    {
        var budget = BoundedWait(ctx, floor: 5.0, cap: 180.0, reserve: 60.0);
        var started = FidelityTime.StartNew();
        var bodies = new List<string>();
        while (!bodies.Contains(lastBody))
        {
            if (started.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"{Py.Repr(lastBody)} never reached the queue; received {Py.Repr(bodies)}");
            }

            bodies.AddRange((await ReceiveAndDelete(ctx, url, waitSeconds: 2)).Select(m => m.Body));
        }

        return bodies;
    }
}
