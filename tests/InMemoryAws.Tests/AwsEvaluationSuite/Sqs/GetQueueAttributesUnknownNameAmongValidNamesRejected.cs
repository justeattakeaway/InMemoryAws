// Translated from behavioral/sqs/check_get_queue_attributes_unknown_name_among_valid_names_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.get-queue-attributes-unknown-name-among-valid-names-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetQueueAttributesUnknownNameAmongValidNamesRejected
{
    private const string Check = "get-queue-attributes-unknown-name-among-valid-names-rejected";
    private const string Unknown = "MessageCount";
    private static readonly string[] Known = ["VisibilityTimeout", "DelaySeconds", "QueueArn"];

    /// <summary>
    /// One unknown name in an otherwise valid AttributeNames list refuses the whole
    /// GetQueueAttributes call, naming that entry; without it the same list returns each value.
    /// </summary>
    [Test]
    [DisplayName("sqs.get-queue-attributes-unknown-name-among-valid-names-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-gqa-mixed-"),
            Attributes = new() { ["VisibilityTimeout"] = "41", ["DelaySeconds"] = "3" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = [.. Known] })).Attributes!;
        Ensure(attrs.Keys.Order(StringComparer.Ordinal).SequenceEqual(Known.Order(StringComparer.Ordinal)),
            $"the valid list returned keys [{string.Join(", ", attrs.Keys.Order(StringComparer.Ordinal))}]");
        Ensure((attrs["VisibilityTimeout"], attrs["DelaySeconds"]) == ("41", "3"),
            $"the valid list returned VisibilityTimeout={attrs["VisibilityTimeout"]}, DelaySeconds={attrs["DelaySeconds"]}");

        foreach (var position in new[] { 0, Known.Length })
        {
            var names = Known.ToList();
            names.Insert(position, Unknown);
            var error = await FidelityContext.CaptureError(() => sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = names }));
            if (error is null)
            {
                throw Fail("the request was expected to be refused, but it returned successfully");
            }

            var got = (error.Code, error.Message);
            Ensure(got == ("InvalidAttributeName", $"Unknown Attribute {Unknown}."),
                $"AttributeNames [{string.Join(", ", names)}] was answered with {got}");
        }

        var again = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = [.. Known] })).Attributes!;
        Ensure(again.Count == attrs.Count && attrs.All(kv => again.GetValueOrDefault(kv.Key) == kv.Value),
            $"the valid list answered {{{string.Join(", ", again)}}} after the refusals, not {{{string.Join(", ", attrs)}}}");
    }
}
