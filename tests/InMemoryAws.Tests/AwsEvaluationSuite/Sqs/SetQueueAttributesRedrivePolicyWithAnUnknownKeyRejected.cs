// Translated from behavioral/sqs/check_set_queue_attributes_redrive_policy_with_an_unknown_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.set-queue-attributes-redrive-policy-with-an-unknown-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SetQueueAttributesRedrivePolicyWithAnUnknownKeyRejected
{
    private const string Check = "set-queue-attributes-redrive-policy-with-an-unknown-key-rejected";

    /// <summary>
    /// SetQueueAttributes refuses a RedrivePolicy with a key beyond deadLetterTargetArn and
    /// maxReceiveCount and keeps the queue's prior policy; the same update without it applies.
    /// </summary>
    [Test]
    [DisplayName("sqs.set-queue-attributes-redrive-policy-with-an-unknown-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var targetName = FidelityContext.UniqueName("sim2real-behav-sqakdlq-");
        var targetUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = targetName, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.DropQueue(sqs, targetUrl));
        CreateQueueRedrivePolicyWithAnUnknownKeyRejected.UrlOf(ctx, targetUrl, targetName);
        var targetArn = CreateQueueRedrivePolicyWithAnUnknownKeyRejected.ArnOf(ctx, await SqsFidelity.QueueArn(sqs, targetUrl), targetName);

        var prior = SqsFidelity.RedrivePolicy(targetArn, 5);
        var srcName = FidelityContext.UniqueName("sim2real-behav-sqaksrc-");
        var srcUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = srcName, Attributes = new() { ["RedrivePolicy"] = prior }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.DropQueue(sqs, srcUrl));
        CreateQueueRedrivePolicyWithAnUnknownKeyRejected.UrlOf(ctx, srcUrl, srcName);
        var before = await Redrive(sqs, srcUrl);
        Ensure(Int(before.GetProperty("maxReceiveCount").ToString()) == 5, $"the initial policy reads back as {before}");

        var widened = $"{{\"deadLetterTargetArn\": \"{targetArn}\", \"maxReceiveCount\": 2, \"redriveDelaySeconds\": 30}}";
        var got = await SqsFidelity.Refusal(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = srcUrl, Attributes = new() { ["RedrivePolicy"] = widened },
        }));
        (string?, string) expected = ("InvalidParameterValue",
            $"Value {widened} for parameter RedrivePolicy is invalid. Reason: Only following " +
            "attributes are supported: [maxReceiveCount, deadLetterTargetArn].");
        Ensure(got == expected, $"an update with an unknown key gave {got}, expected {expected}");

        var kept = await Redrive(sqs, srcUrl);
        Ensure(Py.Equal(kept, before), $"the refused update changed the stored policy from {before} to {kept}");

        await SetAttribute(sqs, srcUrl, "RedrivePolicy", SqsFidelity.RedrivePolicy(targetArn, 2));
        var after = await UntilCount(ctx, sqs, srcUrl, 2);
        Ensure(after.TryGetProperty("deadLetterTargetArn", out var target) && target.GetString() == targetArn,
            "the accepted update names a dead-letter target other than the queue it was given");
        // Read after the accepted update has propagated: the refused key never reached the policy.
        var keys = after.EnumerateObject().Select(p => p.Name).ToHashSet();
        Ensure(keys.SetEquals(["deadLetterTargetArn", "maxReceiveCount"]),
            $"the stored RedrivePolicy carries keys {Sorted(keys)} after the refused update");
    }

    /// <summary>Poll the stored policy until its maxReceiveCount reads <paramref name="count"/>; attribute changes propagate.</summary>
    private static async Task<JsonElement> UntilCount(FidelityContext ctx, AmazonSQSClient sqs, string url, int count)
    {
        var budget = Budget(ctx, 10.0, 90.0, 60.0);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var policy = await Redrive(sqs, url);
            if (Int(policy.GetProperty("maxReceiveCount").ToString()) == count)
            {
                return policy;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"maxReceiveCount never read {count}; last policy {policy}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static async Task<JsonElement> Redrive(AmazonSQSClient sqs, string url) =>
        JsonSerializer.Deserialize<JsonElement>((await Attributes(sqs, url, "RedrivePolicy"))["RedrivePolicy"]);
}
