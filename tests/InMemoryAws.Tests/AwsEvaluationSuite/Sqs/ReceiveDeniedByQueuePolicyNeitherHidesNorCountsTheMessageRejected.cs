// Translated from behavioral/sqs/check_receive_denied_by_queue_policy_neither_hides_nor_counts_the_message_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.receive-denied-by-queue-policy-neither-hides-nor-counts-the-message-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReceiveDeniedByQueuePolicyNeitherHidesNorCountsTheMessageRejected
{
    private const string Check = "receive-denied-by-queue-policy-neither-hides-nor-counts-the-message-rejected";

    /// <summary>
    /// A queue policy's explicit Deny on ReceiveMessage overrides the caller's own allow: the refused
    /// receives leave the message visible and uncounted, sends still work, and once the Deny is removed
    /// the first delivery reports ApproximateReceiveCount 1.
    ///
    /// Reference: https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_evaluation-logic.html
    /// </summary>
    [Test]
    [DisplayName("sqs.receive-denied-by-queue-policy-neither-hides-nor-counts-the-message-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var caller = ctx.CallerArn;
        var name = FidelityContext.UniqueName("sim2real-behav-rcvdeny-");
        var url = await Create(ctx, sqs, name, Check, new() { ["VisibilityTimeout"] = "300" });
        UrlOk(ctx, url, name);
        var arn = ArnOk(ctx, await SqsFidelity.QueueArn(sqs, url), name);

        var policy =
            "{\"Version\": \"2012-10-17\", \"Statement\": [{\"Sid\": \"NoConsumers\", \"Effect\": \"Deny\", " +
            $"\"Principal\": {{\"AWS\": \"arn:aws:iam::{ctx.Account}:root\"}}, " +
            $"\"Action\": \"sqs:ReceiveMessage\", \"Resource\": \"{arn}\"}}]}}";
        await SetAttribute(sqs, url, "Policy", policy);

        // The Deny takes effect after the policy write; probing an empty queue consumes nothing.
        await Until(ctx, "the Deny on ReceiveMessage to take effect", async () =>
        {
            var error = await FidelityContext.CaptureError(() => Receive(sqs, url, wait: 0));
            if (error is null)
            {
                return false;
            }

            return error.Code == "AccessDenied" ? true : throw error.Exception;
        });

        var body = $"held-back:{name}";
        var sentId = IdOk((await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body })).MessageId);

        (string?, string) want = ("AccessDenied",
            $"User: {caller} is not authorized to perform: sqs:receivemessage on resource: {arn} " +
            "with an explicit deny in a resource-based policy");
        for (var i = 0; i < 3; i++)
        {
            var got = await SqsFidelity.Refusal(() => Receive(sqs, url, max: 10, wait: 1, system: ["ApproximateReceiveCount"]),
                "the call was expected to be refused but it succeeded");
            Ensure(got == want, $"a denied ReceiveMessage answered {got}, expected {want}");
        }

        (string Visible, string InFlight) counts = default;
        await Until(ctx, "the sent message to be counted visible", async () => (counts = await SqsFidelity.Counts(sqs, url)).Visible == "1");
        Ensure(counts == ("1", "0"),
            $"after denied receives the queue reports (visible, in flight) {counts}, expected (1, 0)");

        var other = IdOk((await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = $"still-sendable:{name}" })).MessageId);
        Ensure(other != sentId, $"a second send reused MessageId '{other}'");

        await SetAttribute(sqs, url, "Policy", "");

        var seen = new Dictionary<string, Message>();
        await Until(ctx, "both messages to be received once the Deny is removed", async () =>
        {
            var (msgs, error) = await FidelityContext.Capture(() => Receive(sqs, url, max: 10, wait: 1, system: ["ApproximateReceiveCount"]));
            if (error is not null)
            {
                // the removed Deny has not reached every reader yet
                return error.Code == "AccessDenied" ? false : throw error.Exception;
            }

            foreach (var m in msgs!)
            {
                seen.TryAdd(m.MessageId, m);
            }

            return seen.ContainsKey(sentId) && seen.ContainsKey(other);
        });
        var first = seen[sentId];
        Ensure(first.Body == body, $"the held-back message came back as '{first.Body}'");
        Ensure(first.Attributes["ApproximateReceiveCount"] == "1",
            "the first delivery after the denied receives reports ApproximateReceiveCount " +
            $"'{first.Attributes["ApproximateReceiveCount"]}', expected '1'");
        foreach (var m in seen.Values)
        {
            await Delete(sqs, url, m);
        }
    }
}
