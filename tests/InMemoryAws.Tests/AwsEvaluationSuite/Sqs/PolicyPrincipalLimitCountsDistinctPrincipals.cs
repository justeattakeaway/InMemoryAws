// Translated from behavioral/sqs/check_policy_principal_limit_counts_distinct_principals.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.policy-principal-limit-counts-distinct-principals</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyPrincipalLimitCountsDistinctPrincipals
{
    private const string Check = "policy-principal-limit-counts-distinct-principals";
    private const string Unresolved = "Invalid value for the parameter Policy.";

    /// <summary>
    /// The 50-principal statement limit counts distinct principals: 60 entries repeating the account
    /// collapse to its one root ARN, 60 entries naming 50 sessions store exactly those 50, and 61
    /// entries naming 51 sessions are refused as 51 principals, leaving the stored 50 in place.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/quotas-policies.html
    /// </summary>
    [Test]
    [DisplayName("sqs.policy-principal-limit-counts-distinct-principals")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;

        // The check creates this IAM role only so its session ARNs can be the policy's principals;
        // the library resolves no principals, so the role needs no creating here.
        var role = FidelityContext.UniqueName("sim2real-behav-sqsdup-");

        var name = FidelityContext.UniqueName("sim2real-behav-dupq-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var queueArn = $"arn:aws:sqs:{ctx.Region}:{ctx.Account}:{name}";
        var root = $"arn:aws:iam::{ctx.Account}:root";

        await PutPolicy(ctx, sqs, url, Policy(queueArn, Enumerable.Repeat(new[] { root, ctx.Account }, 30).SelectMany(p => p).ToList()));
        var collapsed = await StoredPrincipal(sqs, url);
        Ensure(collapsed is { ValueKind: JsonValueKind.String } && collapsed.Value.GetString() == root,
            $"60 entries naming only this account (root ARN and bare id) stored as {collapsed?.GetRawText()}, " +
            "expected the single root ARN string");

        var sessions = Enumerable.Range(0, 51).Select(i => $"arn:aws:sts::{ctx.Account}:assumed-role/{role}/caller-{i:00}").ToList();
        await PutPolicy(ctx, sqs, url, Policy(queueArn, [.. sessions[..50], .. sessions[..10]]));
        var stored = await StoredPrincipal(sqs, url);
        Ensure(IsExactly(stored, sessions[..50]),
            $"60 entries naming 50 distinct sessions stored {Count(stored)} principal(s): {stored?.GetRawText()}");

        var over = Policy(queueArn, [.. sessions, .. sessions[..10]]);
        var refused = await Refusal(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["Policy"] = over } }));
        Ensure(refused == (
            "InvalidAttributeValue",
            "Invalid value for the parameter 51 principals were found in a statement from the " +
            "submitted policy, max allowed is 50."),
            $"61 entries naming 51 distinct sessions answered {refused}");
        var kept = await StoredPrincipal(sqs, url);
        Ensure(IsExactly(kept, sessions[..50]),
            $"after the refused 51-principal policy the queue stores {Count(kept)} principal(s), expected the earlier 50");

        var sent = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "owner-still-sends" });
        var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 10 })).Messages ?? [];
        Ensure(got.Select(m => m.MessageId).SequenceEqual([sent.MessageId]),
            $"the queue under the 50-principal policy returned [{string.Join(", ", got.Select(m => m.MessageId))}] after one send");
    }

    private static bool IsExactly(JsonElement? principal, List<string> expected) =>
        principal is { ValueKind: JsonValueKind.Array } list
        && list.EnumerateArray().Select(p => p.GetString()!).Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal));

    private static int Count(JsonElement? principal) =>
        principal is { ValueKind: JsonValueKind.Array } list ? list.GetArrayLength() : 0;

    /// <summary>SetQueueAttributes(Policy), re-sent only while SQS cannot yet resolve a new role.</summary>
    private static async Task PutPolicy(FidelityContext ctx, AmazonSQSClient sqs, string url, string policy)
    {
        var delay = 1.0;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var err = await FidelityContext.CaptureError(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
            {
                QueueUrl = url, Attributes = new() { ["Policy"] = policy },
            }));
            if (err is null)
            {
                return;
            }

            if ((err.Code, err.Message) != ("InvalidAttributeValue", Unresolved))
            {
                throw err.Exception;
            }

            if (attempt == 7 || ctx.TimeLeftSeconds < delay + 30)
            {
                throw Fail($"SQS kept refusing the policy's principals: {err}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }
    }

    /// <summary>The (code, message) a call is refused with; a call that succeeds fails the check.</summary>
    private static async Task<(string?, string)> Refusal<T>(Func<Task<T>> call)
        where T : class
    {
        var error = await FidelityContext.CaptureError(call);
        if (error is not null)
        {
            return (error.Code, error.Message ?? "");
        }

        throw Fail("the request was accepted, expected a refusal");
    }

    private static async Task<JsonElement?> StoredPrincipal(AmazonSQSClient sqs, string url)
    {
        var policy = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes?.GetValueOrDefault("Policy");
        using var doc = JsonDocument.Parse(policy ?? "{}");
        var statements = doc.RootElement.TryGetProperty("Statement", out var s) ? s.EnumerateArray().ToList() : [];
        Ensure(statements.Count == 1, $"expected one stored statement, read {policy}");
        return statements[0].TryGetProperty("Principal", out var principal) && principal.TryGetProperty("AWS", out var aws)
            ? aws.Clone()
            : null;
    }

    private static string Policy(string queueArn, List<string> principals) => JsonSerializer.Serialize(new
    {
        Version = "2012-10-17",
        Statement = new[]
        {
            new
            {
                Sid = "OwnPrincipalsMaySend", Effect = "Allow",
                Principal = new { AWS = principals },
                Action = "sqs:SendMessage", Resource = queueArn,
            },
        },
    });
}
