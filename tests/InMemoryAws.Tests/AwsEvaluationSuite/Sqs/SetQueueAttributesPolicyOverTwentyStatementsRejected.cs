// Translated from behavioral/sqs/check_set_queue_attributes_policy_over_twenty_statements_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.set-queue-attributes-policy-over-twenty-statements-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SetQueueAttributesPolicyOverTwentyStatementsRejected
{
    private const string Check = "set-queue-attributes-policy-over-twenty-statements-rejected";
    private const int MaxStatements = 20;

    /// <summary>
    /// SetQueueAttributes stores a Policy of exactly 20 statements and refuses one of 21 with
    /// OverLimit, leaving the stored 20-statement policy in place.
    /// </summary>
    [Test]
    [DisplayName("sqs.set-queue-attributes-policy-over-twenty-statements-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-polstmts-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes!["QueueArn"];
        var partition = queueArn.Split(':')[1];
        var ownerRoot = $"arn:{partition}:iam::{ctx.Account}:root";

        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url, Attributes = new() { ["Policy"] = Document(queueArn, ownerRoot, MaxStatements) },
        });
        var expected = Enumerable.Range(0, MaxStatements).Select(n => $"OwnerSend{n:00}").ToList();
        var sids = await Sids(sqs, url);
        Ensure(sids.SequenceEqual(expected), $"a 20-statement policy was stored with statement ids [{string.Join(", ", sids)}]");

        const int over = MaxStatements + 1;
        var error = await FidelityContext.CaptureError(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url, Attributes = new() { ["Policy"] = Document(queueArn, ownerRoot, over) },
        }));
        if (error is null)
        {
            throw Fail("the call was expected to be refused but answered successfully");
        }

        var got = (error.Code, error.Message ?? "");
        Ensure(got == ("OverLimit", $"{over} statements were found in the submitted policy, max allowed is 20"),
            $"a {over}-statement policy answered {got}");
        var after = await Sids(sqs, url);
        Ensure(after.SequenceEqual(expected), $"the refused {over}-statement policy changed the stored statement ids to [{string.Join(", ", after)}]");
    }

    /// <summary>A queue policy of ``count`` statements, each granting the owning account one send.</summary>
    private static string Document(string queueArn, string ownerRoot, int count) => JsonSerializer.Serialize(new
    {
        Version = "2012-10-17",
        Statement = Enumerable.Range(0, count).Select(n => new
        {
            Sid = $"OwnerSend{n:00}", Effect = "Allow", Principal = new { AWS = ownerRoot },
            Action = "sqs:SendMessage", Resource = queueArn,
        }),
    });

    /// <summary>The statement ids of the queue's stored policy, in stored order.</summary>
    private static async Task<List<string>> Sids(AmazonSQSClient sqs, string url)
    {
        var stored = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes!;
        using var doc = JsonDocument.Parse(stored["Policy"]);
        return doc.RootElement.GetProperty("Statement").EnumerateArray().Select(s => s.GetProperty("Sid").GetString()!).ToList();
    }
}
