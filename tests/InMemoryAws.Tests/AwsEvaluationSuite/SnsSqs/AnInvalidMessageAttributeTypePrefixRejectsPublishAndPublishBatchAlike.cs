// Translated from behavioral/sns__sqs/check_an_invalid_message_attribute_type_prefix_rejects_publish_and_publish_batch_alike.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.an-invalid-message-attribute-type-prefix-rejects-publish-and-publish-batch-alike</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnInvalidMessageAttributeTypePrefixRejectsPublishAndPublishBatchAlike
{
    private const string Scenario = "sns-sqs-attr-type-prefix";

    // Publish and PublishBatch both raise this exact pair for an attribute whose DataType does not
    // start with a recognised prefix.
    private static readonly (string Code, string Message) BadTypePrefix = (
        "ParameterValueInvalid",
        "The message attribute 'category' has an invalid message attribute type, the set of " +
        "supported type prefixes is Binary, Number, and String.");

    /// <summary>
    /// Publish and PublishBatch refuse an attribute whose DataType prefix is unrecognised with
    /// the same ParameterValueInvalid message; a refused batch entry fails the whole call, while a
    /// legal String.custom attribute is accepted and its batch alone reaches the queue.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.an-invalid-message-attribute-type-prefix-rejects-publish-and-publish-batch-alike")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        // The Python tags its topic and queue with sim2real:managed=true as well; nothing reads it.
        var topicArn = await CreateTopic(ctx, "sim2real-behav-sns-sqs-dtp-t-", Scenario);
        var (queueUrl, queueArn) = await CreateQueue(ctx, "sim2real-behav-sns-sqs-dtp-q-", Scenario, topicArn);
        await SubscribeRawAndConfirm(ctx, topicArn, queueArn);

        var runId = FidelityContext.UniqueName("sim2real-behav-sns-sqs-dtp-run-");
        Dictionary<string, SnsMessageAttributeValue> BadAttrs() => new() { ["category"] = new() { DataType = "Strin", StringValue = "promo" } };

        var rejectedSolo = $"{runId}-solo-bad";
        await ExpectError(() => sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = rejectedSolo, MessageAttributes = BadAttrs() }),
            BadTypePrefix.Code, BadTypePrefix.Message);

        var rejectedA = $"{runId}-batch1-a";
        var rejectedBad = $"{runId}-batch1-bad";
        var rejectedC = $"{runId}-batch1-c";
        await ExpectError(() => sns.PublishBatchAsync(new PublishBatchRequest
            {
                TopicArn = topicArn,
                PublishBatchRequestEntries =
                [
                    new() { Id = "a", Message = rejectedA },
                    new() { Id = "b", Message = rejectedBad, MessageAttributes = BadAttrs() },
                    new() { Id = "c", Message = rejectedC },
                ],
            }),
            BadTypePrefix.Code, BadTypePrefix.Message);

        var acceptedA = $"{runId}-batch2-a";
        var acceptedCustom = $"{runId}-batch2-custom";
        var acceptedC = $"{runId}-batch2-c";
        var resp = await sns.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = topicArn,
            PublishBatchRequestEntries =
            [
                new() { Id = "a", Message = acceptedA },
                new()
                {
                    Id = "custom", Message = acceptedCustom,
                    MessageAttributes = new() { ["category"] = new() { DataType = "String.custom", StringValue = "promo" } },
                },
                new() { Id = "c", Message = acceptedC },
            ],
        });
        var successfulIds = (resp.Successful ?? []).Select(e => e.Id).ToHashSet();
        Ensure(successfulIds.SetEquals(["a", "custom", "c"]),
            "expected all three entries with the legal String.custom attribute accepted, " +
            $"got Successful={Py.Repr(Rows(resp.Successful))} Failed={Py.Repr(Rows(resp.Failed))}");
        Ensure((resp.Failed ?? []).Count == 0, $"expected no Failed entries, got {Py.Repr(Rows(resp.Failed))}");

        await AwaitBodies(ctx, queueUrl,
            wanted: [acceptedA, acceptedCustom, acceptedC],
            forbidden: [rejectedSolo, rejectedA, rejectedBad, rejectedC],
            timeoutS: 90.0);
    }

    /// <summary>Subscribe the queue with raw delivery and poll until it leaves PendingConfirmation.</summary>
    private static async Task SubscribeRawAndConfirm(FidelityContext ctx, string topicArn, string queueArn, double timeoutS = 60.0)
    {
        var subArn = await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });
        var deadline = FidelityTime.StartNew();
        string? pending = null;
        while (deadline.Elapsed < TimeSpan.FromSeconds(timeoutS))
        {
            pending = (await ctx.Sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = subArn }))
                .Attributes.GetValueOrDefault("PendingConfirmation");
            if (pending == "false")
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }

        throw Fail($"subscription stayed PendingConfirmation={Py.Repr(pending)} after {timeoutS}s");
    }

    /// <summary>Call fn(); raise on an unexpected success, else assert the exact (code, message).</summary>
    private static async Task ExpectError<T>(Func<Task<T>> fn, string code, string message)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        if (error is null)
        {
            throw Fail($"expected {code} ({Py.Repr(message)}), but the call SUCCEEDED: {result}");
        }

        Ensure(error.Code == code, $"expected error code {Py.Repr(code)}, got {error}");
        Ensure(error.Message == message, $"expected message {Py.Repr(message)}, got {Py.Repr(error.Message)}");
    }

    /// <summary>Drain until every <paramref name="wanted"/> body has arrived; raise at once on any <paramref name="forbidden"/> body.</summary>
    private static async Task AwaitBodies(FidelityContext ctx, string queueUrl, HashSet<string> wanted, HashSet<string> forbidden, double timeoutS)
    {
        var seen = new HashSet<string>();
        var deadline = FidelityTime.StartNew();
        while (!wanted.IsSubsetOf(seen))
        {
            foreach (var msg in await ReceiveAndDelete(ctx, queueUrl, waitSeconds: 5))
            {
                var body = msg.Body ?? "";
                Ensure(!forbidden.Contains(body),
                    "a message from a refused Publish or PublishBatch call arrived at the queue " +
                    $"({Py.Repr(body)}); nothing from a refused call may be delivered");
                if (wanted.Contains(body))
                {
                    seen.Add(body);
                }
            }

            if (!wanted.IsSubsetOf(seen) && deadline.Elapsed >= TimeSpan.FromSeconds(timeoutS))
            {
                throw Fail($"{Py.Repr(wanted.Except(seen).Order(StringComparer.Ordinal).ToList())} never arrived within {timeoutS}s");
            }
        }
    }
}
