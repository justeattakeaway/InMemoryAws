// Translated from behavioral/sqs/check_add_permission_naming_a_batch_action_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.add-permission-naming-a-batch-action-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AddPermissionNamingABatchActionRejected
{
    private const string Check = "add-permission-naming-a-batch-action-rejected";

    private static readonly string[] BatchActions = ["SendMessageBatch", "DeleteMessageBatch", "ChangeMessageVisibilityBatch"];

    /// <summary>
    /// AddPermission refuses a batch action name, since the singular action grants its batch form;
    /// each refused grant leaves the queue policy holding only the accepted SendMessage statement.
    /// </summary>
    [Test]
    [DisplayName("sqs.add-permission-naming-a-batch-action-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-addperm-batch-"),
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        await sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = url, Label = "singular-send", AWSAccountIds = [ctx.Account], Actions = ["SendMessage"],
        });
        var granted = await Statements(sqs, url);
        Ensure(granted.Keys.ToHashSet().SetEquals(["singular-send"]),
            $"after one accepted grant the policy Sids were [{string.Join(", ", granted.Keys.Order(StringComparer.Ordinal))}], expected ['singular-send']");
        Ensure(granted["singular-send"].GetProperty("Action").ToString() == "SQS:SendMessage",
            $"the accepted grant stored Action {granted["singular-send"].GetProperty("Action")}, expected 'SQS:SendMessage'");

        foreach (var action in BatchActions)
        {
            var label = $"batch-{action.ToLowerInvariant()}";
            var (code, message) = await Refusal(() => sqs.AddPermissionAsync(new AddPermissionRequest
            {
                QueueUrl = url, Label = label, AWSAccountIds = [ctx.Account], Actions = [action],
            }));
            var expected = ("InvalidParameterValue",
                $"Value SQS:{action} for parameter ActionName is invalid. " +
                "Reason: Please refer to the appropriate WSDL for a list of valid actions.");
            Ensure((code, message) == expected, $"AddPermission naming {action} answered ({code}, {message})");
        }

        var after = await Statements(sqs, url);
        Ensure(after.Keys.ToHashSet().SetEquals(["singular-send"]),
            $"refused batch grants changed the policy Sids to [{string.Join(", ", after.Keys.Order(StringComparer.Ordinal))}]");
        Ensure(after["singular-send"].GetProperty("Action").ToString() == "SQS:SendMessage",
            $"the surviving statement's Action became {after["singular-send"].GetProperty("Action")}");
    }

    /// <summary>(code, message) of the ClientError ``call`` raises; a call that succeeds fails the check.</summary>
    private static async Task<(string? Code, string? Message)> Refusal<T>(Func<Task<T>> call)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(call);
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        throw Fail($"AddPermission was expected to be refused but returned {answer}");
    }

    /// <summary>The queue policy's statements keyed by Sid; an absent policy reads as no statements.</summary>
    private static async Task<Dictionary<string, JsonElement>> Statements(AmazonSQSClient sqs, string url)
    {
        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes ?? [];
        if (!attrs.TryGetValue("Policy", out var policy))
        {
            return [];
        }

        using var doc = JsonDocument.Parse(policy);
        return doc.RootElement.GetProperty("Statement").EnumerateArray()
            .ToDictionary(s => s.GetProperty("Sid").GetString()!, s => s.Clone());
    }
}
