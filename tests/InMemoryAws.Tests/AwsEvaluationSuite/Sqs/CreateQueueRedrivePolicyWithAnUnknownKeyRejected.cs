// Translated from behavioral/sqs/check_create_queue_redrive_policy_with_an_unknown_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json;
using System.Text.RegularExpressions;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.create-queue-redrive-policy-with-an-unknown-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateQueueRedrivePolicyWithAnUnknownKeyRejected
{
    private const string Check = "create-queue-redrive-policy-with-an-unknown-key-rejected";

    /// <summary>
    /// CreateQueue refuses a RedrivePolicy carrying a key beyond deadLetterTargetArn and
    /// maxReceiveCount and creates no queue; the same policy without that key is stored as sent.
    /// </summary>
    [Test]
    [DisplayName("sqs.create-queue-redrive-policy-with-an-unknown-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var dlqName = FidelityContext.UniqueName("sim2real-behav-rpkdlq-");
        var dlqUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = dlqName, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.DropQueue(sqs, dlqUrl));
        UrlOf(ctx, dlqUrl, dlqName);
        var dlqArn = ArnOf(ctx, await SqsFidelity.QueueArn(sqs, dlqUrl), dlqName);

        var source = FidelityContext.UniqueName("sim2real-behav-rpksrc-");
        // Registered first so an unexpected acceptance of the refused create is still removed.
        ctx.OnCleanup(SqsFidelity.Teardown(
            async () => await sqs.DeleteQueueAsync((await sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = source })).QueueUrl),
            SqsFidelity.QueueGone));

        var extra = $"{{\"deadLetterTargetArn\": \"{dlqArn}\", \"maxReceiveCount\": 3, \"retryLimit\": 3}}";
        var got = await SqsFidelity.Refusal(() => sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = source, Attributes = new() { ["RedrivePolicy"] = extra }, Tags = new() { ["sim2real"] = Check },
        }));
        (string?, string) expected = ("InvalidParameterValue",
            $"Value {extra} for parameter RedrivePolicy is invalid. Reason: Only following " +
            "attributes are supported: [maxReceiveCount, deadLetterTargetArn].");
        Ensure(got == expected, $"a RedrivePolicy with an unknown key gave {got}, expected {expected}");

        var absent = await SqsFidelity.Refusal(() => sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = source }));
        Ensure(absent == (Gone, "The specified queue does not exist."),
            $"after the refused create, GetQueueUrl gave {absent} instead of the not-found refusal");

        var plain = SqsFidelity.RedrivePolicy(dlqArn, 3);
        var srcUrl = UrlOf(ctx, (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = source, Attributes = new() { ["RedrivePolicy"] = plain }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl, source);
        using var stored = JsonDocument.Parse((await Attributes(sqs, srcUrl, "RedrivePolicy"))["RedrivePolicy"]);
        Ensure(stored.RootElement.TryGetProperty("deadLetterTargetArn", out var target) && target.GetString() == dlqArn,
            "the stored RedrivePolicy names a dead-letter target other than the queue it was given");
        Ensure(stored.RootElement.TryGetProperty("maxReceiveCount", out var count) && Int(count.ToString()) == 3,
            $"the stored maxReceiveCount is {count}, expected 3");
        var keys = stored.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet();
        Ensure(keys.SetEquals(["deadLetterTargetArn", "maxReceiveCount"]), $"the stored RedrivePolicy carries keys {Sorted(keys)}");
    }

    /// <summary><paramref name="url"/> after asserting it is the queue URL AWS documents for <paramref name="name"/> in this account.</summary>
    internal static string UrlOf(FidelityContext ctx, string url, string name)
    {
        Ensure(FullMatch($"https?://[^/]+/{Regex.Escape(ctx.Account)}/{Regex.Escape(name)}", url), $"the queue URL for '{name}' is '{url}'");
        return url;
    }

    /// <summary><paramref name="arn"/> after asserting it is the queue ARN for <paramref name="name"/> in this Region and account.</summary>
    internal static string ArnOf(FidelityContext ctx, string arn, string name)
    {
        Ensure(FullMatch($"arn:[^:]+:sqs:{Regex.Escape(ctx.Region)}:{Regex.Escape(ctx.Account)}:{Regex.Escape(name)}", arn),
            $"the QueueArn for '{name}' is '{arn}'");
        return arn;
    }
}
