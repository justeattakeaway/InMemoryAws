// Translated from behavioral/sqs/check_create_queue_policy_over_fifty_principals_creates_nothing_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.create-queue-policy-over-fifty-principals-creates-nothing-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateQueuePolicyOverFiftyPrincipalsCreatesNothingRejected
{
    private const string Check = "create-queue-policy-over-fifty-principals-creates-nothing-rejected";
    private const string Unresolved = "Invalid value for the parameter Policy.";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// CreateQueue refuses a Policy statement naming 51 distinct principals and creates no queue;
    /// the same statement with 50 principals creates the queue and stores all 50.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/quotas-policies.html
    /// </summary>
    [Test]
    [DisplayName("sqs.create-queue-policy-over-fifty-principals-creates-nothing-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;

        // The check creates this IAM role only so its session ARNs can be the policy's principals;
        // the library resolves no principals, so the role needs no creating here.
        var role = FidelityContext.UniqueName("sim2real-behav-sqsprin-");

        var name = FidelityContext.UniqueName("sim2real-behav-prinq-");
        var queueArn = $"arn:aws:sqs:{ctx.Region}:{ctx.Account}:{name}";
        var sessions = Enumerable.Range(0, 51).Select(i => $"arn:aws:sts::{ctx.Account}:assumed-role/{role}/sender-{i:00}").ToList();

        var (refusedQueue, refused) = await Create(ctx, sqs, name, StatementPolicy(queueArn, sessions));
        if (refusedQueue?.QueueUrl is { } refusedUrl)
        {
            ctx.OnCleanup(() => sqs.DeleteQueueAsync(refusedUrl));
        }

        Ensure(refused is not null && (refused.Code, refused.Message) == (
            "InvalidAttributeValue",
            "Invalid value for the parameter 51 principals were found in a statement from the " +
            "submitted policy, max allowed is 50."),
            $"CreateQueue with 51 principals in one statement answered {(object?)refused ?? refusedQueue?.QueueUrl}");

        var lookup = await FidelityContext.CaptureError(() => sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name }));
        Ensure(lookup is not null && (lookup.Code, lookup.Message) == (Gone, "The specified queue does not exist."),
            $"after the refused CreateQueue, GetQueueUrl for its name answered {lookup}");

        var (created, createError) = await Create(ctx, sqs, name, StatementPolicy(queueArn, sessions[..50]));
        Ensure(created?.QueueUrl is not null, $"CreateQueue with 50 principals in one statement answered {createError}");
        var url = created.QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy", "QueueArn"] })).Attributes!;
        Ensure(attrs.GetValueOrDefault("QueueArn") == queueArn, $"the created queue reports ARN {attrs.GetValueOrDefault("QueueArn")}");
        using var doc = JsonDocument.Parse(attrs.GetValueOrDefault("Policy") ?? "{}");
        var stored = doc.RootElement.TryGetProperty("Statement", out var s) ? s.EnumerateArray().ToList() : [];
        List<string>? principals = null;
        if (stored.Count == 1 && stored[0].TryGetProperty("Principal", out var principal)
            && principal.TryGetProperty("AWS", out var aws) && aws.ValueKind == JsonValueKind.Array)
        {
            principals = aws.EnumerateArray().Select(p => p.GetString()!).ToList();
        }

        Ensure(principals is not null && principals.Order(StringComparer.Ordinal).SequenceEqual(sessions[..50].Order(StringComparer.Ordinal)),
            $"the stored statement names {principals?.Count ?? 0} principal(s), expected the 50 sent: {attrs.GetValueOrDefault("Policy")}");
    }

    /// <summary>CreateQueue with ``policy``, re-sent while SQS cannot yet resolve the new role (IAM lag).</summary>
    private static async Task<(CreateQueueResponse?, AwsError?)> Create(FidelityContext ctx, AmazonSQSClient sqs, string name, string policy)
    {
        var delay = 1.0;
        (CreateQueueResponse?, AwsError?) got = default;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            got = await FidelityContext.Capture(() => sqs.CreateQueueAsync(new CreateQueueRequest
            {
                QueueName = name, Attributes = new() { ["Policy"] = policy }, Tags = new() { ["sim2real"] = Check },
            }));
            if (got.Item2 is not { Code: "InvalidAttributeValue", Message: Unresolved })
            {
                return got;
            }

            if (ctx.TimeLeftSeconds < delay + 30)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        throw Fail($"SQS kept refusing the new role's sessions as principals: {got.Item2}");
    }

    private static string StatementPolicy(string queueArn, List<string> principals) => JsonSerializer.Serialize(new
    {
        Version = "2012-10-17",
        Statement = new[]
        {
            new
            {
                Sid = "OwnSessionsMaySend", Effect = "Allow",
                Principal = new { AWS = principals },
                Action = "sqs:SendMessage", Resource = queueArn,
            },
        },
    });
}
