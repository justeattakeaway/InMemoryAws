// Translated from behavioral/sqs/check_create_queue_malformed_redrive_allow_policy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.create-queue-malformed-redrive-allow-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateQueueMalformedRedriveAllowPolicyRejected
{
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";
    private const string Refusal =
        "Invalid value for the parameter RedriveAllowPolicy. Reason: Amazon SQS can't create the " +
        "redrive allow policy, as it\u2019s in an unsupported format.";

    /// <summary>
    /// CreateQueue refuses a RedriveAllowPolicy that is empty, lacks redrivePermission, gives
    /// sourceQueueArns as a string or is not JSON, creating no queue; the well-formed policy is kept.
    /// </summary>
    [Test]
    [DisplayName("sqs.create-queue-malformed-redrive-allow-policy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var source = $"arn:aws:sqs:{ctx.Region}:{ctx.Account}:x";
        (string Label, string Policy)[] malformed =
        [
            ("empty-object", "{}"),
            ("no-permission", $"{{\"sourceQueueArns\": [\"{source}\"]}}"),
            ("arns-as-string", $"{{\"redrivePermission\": \"byQueue\", \"sourceQueueArns\": \"{source}\"}}"),
            ("not-json", "{\"redrivePermission\":\"allowAll\""),
        ];

        var goodName = FidelityContext.UniqueName("sim2real-behav-rap-ok-");
        var goodPolicy = $"{{\"redrivePermission\": \"byQueue\", \"sourceQueueArns\": [\"{source}\"]}}";
        var goodUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = goodName, Attributes = new() { ["RedriveAllowPolicy"] = goodPolicy },
            Tags = new() { ["sim2real"] = "sqs-redrive-allow-policy" },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(goodUrl), Gone));
        Ensure(goodUrl.EndsWith($"/{goodName}", StringComparison.Ordinal), $"CreateQueue returned QueueUrl '{goodUrl}'");
        var stored = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = goodUrl, AttributeNames = ["RedriveAllowPolicy"] })).Attributes;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored["RedriveAllowPolicy"]), JsonNode.Parse(goodPolicy)),
            $"the well-formed policy read back as '{stored.GetValueOrDefault("RedriveAllowPolicy")}'");

        foreach (var (label, policy) in malformed)
        {
            var name = FidelityContext.UniqueName($"sim2real-behav-rap-{label}-");
            // Registered before the create so a wrongly accepted queue is still deleted.
            ctx.OnCleanup(SqsFidelity.Teardown(async () => await sqs.DeleteQueueAsync((await sqs.GetQueueUrlAsync(name)).QueueUrl), Gone));
            var err = await SqsFidelity.Error(() => sqs.CreateQueueAsync(new CreateQueueRequest
            {
                QueueName = name, Attributes = new() { ["RedriveAllowPolicy"] = policy },
                Tags = new() { ["sim2real"] = "sqs-redrive-allow-policy" },
            }));
            var got = (err.Code, err.Message, (int)err.StatusCode);
            Ensure(got == ("InvalidAttributeValue", Refusal, 400), $"RedriveAllowPolicy {label} ('{policy}') was answered {got}");
            var absentErr = await SqsFidelity.Error(() => sqs.GetQueueUrlAsync(name));
            var absent = (absentErr.Code, absentErr.Message, (int)absentErr.StatusCode);
            Ensure(absent == (Gone, "The specified queue does not exist.", 400), $"after the refused {label} create, GetQueueUrl answered {absent}");
        }
    }
}
