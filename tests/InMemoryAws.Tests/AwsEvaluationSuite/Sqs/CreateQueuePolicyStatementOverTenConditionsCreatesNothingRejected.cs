// Translated from behavioral/sqs/check_create_queue_policy_statement_over_ten_conditions_creates_nothing_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.create-queue-policy-statement-over-ten-conditions-creates-nothing-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateQueuePolicyStatementOverTenConditionsCreatesNothingRejected
{
    private const string Check = "create-queue-policy-statement-over-ten-conditions-creates-nothing-rejected";
    private const int ConditionCap = 10;
    private const string Absent = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// CreateQueue accepts a Policy statement carrying 10 conditions and stores it; with 11 in
    /// the statement it answers InvalidParameterValue and creates no queue of that name.
    /// </summary>
    [Test]
    [DisplayName("sqs.create-queue-policy-statement-over-ten-conditions-creates-nothing-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var partition = ctx.CallerArn.Split(':')[1];
        var root = $"arn:{partition}:iam::{ctx.Account}:root";
        string ArnOf(string queueName) => $"arn:{partition}:sqs:{ctx.Region}:{ctx.Account}:{queueName}";

        var accepted = FidelityContext.UniqueName("sim2real-cq10cond-");
        var conditions = Conditions(ConditionCap);
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = accepted, Tags = new() { ["sim2real"] = Check },
            Attributes = new() { ["Policy"] = GuardedPolicy(ArnOf(accepted), root, conditions) },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var policy = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes!["Policy"];
        Dictionary<string, string?> kept;
        using (var stored = JsonDocument.Parse(policy))
        {
            kept = stored.RootElement.GetProperty("Statement")[0].GetProperty("Condition").GetProperty("StringLike")
                .EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.GetRawText());
        }

        Ensure(kept.Count == conditions.Count && conditions.All(kv => kept.GetValueOrDefault(kv.Key) == kv.Value),
            $"the 10-condition statement was stored with conditions {{{string.Join(", ", kept)}}}");

        var refused = FidelityContext.UniqueName("sim2real-cq11cond-");
        // Registered before the call: a target that wrongly accepts it leaves a queue behind.
        ctx.OnCleanup(async () => await sqs.DeleteQueueAsync((await sqs.GetQueueUrlAsync(refused)).QueueUrl));
        const int over = ConditionCap + 1;
        var got = await Refusal(() => sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = refused, Tags = new() { ["sim2real"] = Check },
            Attributes = new() { ["Policy"] = GuardedPolicy(ArnOf(refused), root, Conditions(over)) },
        }));
        Ensure(got == ("InvalidParameterValue", $"{over} conditions were found in a statement from the submitted policy, max allowed is 10"),
            $"CreateQueue with an {over}-condition statement answered {got}");
        var lookup = await Refusal(() => sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = refused }));
        Ensure(lookup == (Absent, "The specified queue does not exist."), $"after the refused CreateQueue, GetQueueUrl answered {lookup}");
    }

    /// <summary>``(code, message)`` of the error ``fn`` raises; a success raises, quoting what came back.</summary>
    private static async Task<(string?, string)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code, error.Message ?? "");
        }

        throw Fail($"the call was expected to be refused but answered {answer}");
    }

    private static Dictionary<string, string> Conditions(int keys) =>
        Enumerable.Range(0, keys).ToDictionary(c => $"aws:PrincipalTag/tier-{c}", _ => "gold*");

    /// <summary>One statement granting the owner ReceiveMessage behind ``keys`` principal-tag conditions.</summary>
    private static string GuardedPolicy(string queueArn, string root, Dictionary<string, string> conditions) => JsonSerializer.Serialize(new
    {
        Version = "2012-10-17",
        Statement = new[]
        {
            new
            {
                Sid = "TaggedReceivers",
                Effect = "Allow",
                Principal = new { AWS = root },
                Action = "sqs:ReceiveMessage",
                Resource = queueArn,
                Condition = new { StringLike = conditions },
            },
        },
    });
}
