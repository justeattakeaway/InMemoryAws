// Translated from behavioral/sns/check_fifo_content_based_deduplication_toggle_gates_publishes_without_a_deduplication_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.fifo-content-based-deduplication-toggle-gates-publishes-without-a-deduplication-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoContentBasedDeduplicationToggleGatesPublishesWithoutADeduplicationId
{
    private const string Check = "fifo-content-based-deduplication-toggle-gates-publishes-without-a-deduplication-id";

    private const string Group = "grp-a";

    private static readonly (string? Code, string? Message) NeedsId =
        ("InvalidParameter",
            "Invalid parameter: The topic should either have ContentBasedDeduplication enabled or MessageDeduplicationId provided explicitly");

    /// <summary>
    /// Turning ContentBasedDeduplication on for a live FIFO topic lets a Publish without
    /// MessageDeduplicationId through and collapses a repeat of its body; turning it off refuses it again.
    /// </summary>
    [Test]
    [DisplayName("sns.fifo-content-based-deduplication-toggle-gates-publishes-without-a-deduplication-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-cbd-flip-") + ".fifo";
        var arn = await CreateTopicNamed(ctx, name, Check, new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = "false" });
        TopicPartition(ctx, arn, name);
        var body = $"order-{name}";

        Task<PublishResponse> Idless(string text) =>
            sns.PublishAsync(new PublishRequest { TopicArn = arn, Message = text, MessageGroupId = Group });

        Task<SetTopicAttributesResponse> SetContentBased(string value) => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = arn, AttributeName = "ContentBasedDeduplication", AttributeValue = value,
        });

        var before = await Refusal(() => Idless(body), PublishRepr);
        Ensure(before == NeedsId, $"with deduplication off an id-less publish gave {Py.Repr(before)}");

        await SetContentBased("true");
        var (first, _) = await Until(ctx, () => Idless(body), "ok", "after turning content deduplication on");
        Ensure(!string.IsNullOrEmpty(first!.SequenceNumber), $"an accepted FIFO publish carried no SequenceNumber: {PublishRepr(first)}");
        var (repeat, _) = await Until(ctx, () => Idless(body), "ok", "repeating the same body");
        Ensure(UuidMessageId(repeat!) == UuidMessageId(first),
            $"a repeat of the same body got MessageId {Py.Repr(repeat!.MessageId)}, not the first {Py.Repr(first.MessageId)}");
        var (other, _) = await Until(ctx, () => Idless(body + "-2"), "ok", "publishing a different body");
        Ensure(UuidMessageId(other!) != first.MessageId, "a different body was collapsed into the first message");

        await SetContentBased("false");
        var (_, after) = await Until(ctx, () => Idless(body + "-3"), "refused", "after turning content deduplication off");
        Ensure(after == NeedsId, $"with deduplication off again an id-less publish gave {Py.Repr(after)}");
        var explicitId = await sns.PublishAsync(new PublishRequest
        {
            TopicArn = arn, Message = body + "-3", MessageGroupId = Group, MessageDeduplicationId = "explicit-3",
        });
        Ensure(!string.IsNullOrEmpty(explicitId.SequenceNumber), $"a publish with an explicit id was not sequenced: {PublishRepr(explicitId)}");
        var stored = (await TopicAttributes(ctx, arn)).GetValueOrDefault("ContentBasedDeduplication");
        Ensure(stored == "false", $"the topic reads ContentBasedDeduplication={Py.Repr(stored)} after turning it off");
    }

    /// <summary>
    /// Repeat one publish until its outcome is <paramref name="want"/> (<c>ok</c> or <c>refused</c>); an
    /// attribute change may take a moment to reach the publish path. Only the documented missing-id
    /// refusal is waited through.
    /// </summary>
    private static async Task<(PublishResponse? Response, (string? Code, string? Message) Error)> Until(
        FidelityContext ctx, Func<Task<PublishResponse>> call, string want, string what)
    {
        var budget = Within(ctx, 5.0, 60.0, 30.0);
        var clock = FidelityTime.StartNew();
        var delay = 0.5;
        var last = "";
        for (var i = 0; i < 10; i++)
        {
            var (response, error) = await FidelityContext.Capture(call);
            var kind = error is null ? "ok" : "refused";
            (string? Code, string? Message) refusal = (error?.Code, error?.Message);
            if (kind == want)
            {
                return (response, refusal);
            }

            last = response is null ? Py.Repr(refusal) : PublishRepr(response);
            if (kind == "refused" && refusal != NeedsId)
            {
                throw Fail($"{what}: publish refused with {last}");
            }

            if (Past(clock, budget))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 2.0);
        }

        throw Fail($"{what}: the publish never reached {Py.Repr(want)}; last answer {last}");
    }
}
