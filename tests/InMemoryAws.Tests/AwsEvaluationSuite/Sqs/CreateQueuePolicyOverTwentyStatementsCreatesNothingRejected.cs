// Translated from behavioral/sqs/check_create_queue_policy_over_twenty_statements_creates_nothing_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.create-queue-policy-over-twenty-statements-creates-nothing-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateQueuePolicyOverTwentyStatementsCreatesNothingRejected
{
    private const string Check = "create-queue-policy-over-twenty-statements-creates-nothing-rejected";
    private const int StatementCap = 20;
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// CreateQueue with a Policy attribute of 20 statements creates the queue holding all 20;
    /// with 21 it answers InvalidParameterValue and no queue of that name exists afterwards.
    /// </summary>
    [Test]
    [DisplayName("sqs.create-queue-policy-over-twenty-statements-creates-nothing-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var partition = ctx.CallerArn.Split(':')[1];
        var root = $"arn:{partition}:iam::{ctx.Account}:root";
        string ArnOf(string queueName) => $"arn:{partition}:sqs:{ctx.Region}:{ctx.Account}:{queueName}";

        var kept = FidelityContext.UniqueName("sim2real-cq20stmt-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = kept, Tags = new() { ["sim2real"] = Check },
            Attributes = new() { ["Policy"] = Grants(ArnOf(kept), root, StatementCap) },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var stored = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy", "QueueArn"] })).Attributes!;
        List<string> sids;
        using (var doc = JsonDocument.Parse(stored["Policy"]))
        {
            sids = doc.RootElement.GetProperty("Statement").EnumerateArray().Select(st => st.GetProperty("Sid").GetString()!).Order(StringComparer.Ordinal).ToList();
        }

        Ensure(sids.SequenceEqual(Enumerable.Range(0, StatementCap).Select(k => $"ReadAttrs{k}").Order(StringComparer.Ordinal)),
            $"the 20-statement queue holds statement ids [{string.Join(", ", sids)}]");
        Ensure(stored["QueueArn"] == ArnOf(kept), $"the created queue's ARN has an unexpected form: {stored["QueueArn"]}");

        var refused = FidelityContext.UniqueName("sim2real-cq21stmt-");
        // Registered before the call: a target that wrongly accepts it leaves a queue behind.
        ctx.OnCleanup(async () => await sqs.DeleteQueueAsync((await sqs.GetQueueUrlAsync(refused)).QueueUrl));
        var got = await Refusal(() => sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = refused, Tags = new() { ["sim2real"] = Check },
            Attributes = new() { ["Policy"] = Grants(ArnOf(refused), root, StatementCap + 1) },
        }));
        Ensure(got == ("InvalidParameterValue", "21 statements were found in the submitted policy, max allowed is 20"),
            $"CreateQueue with a 21-statement policy answered {got}");
        var lookup = await Refusal(() => sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = refused }));
        Ensure(lookup == (Gone, "The specified queue does not exist."), $"after the refused CreateQueue, GetQueueUrl answered {lookup}");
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

    /// <summary>A policy document with ``how_many`` statements letting the owning account read attributes.</summary>
    private static string Grants(string queueArn, string root, int howMany) => JsonSerializer.Serialize(new
    {
        Version = "2012-10-17",
        Statement = Enumerable.Range(0, howMany).Select(k => new
        {
            Sid = $"ReadAttrs{k}", Effect = "Allow", Principal = new { AWS = root },
            Action = "sqs:GetQueueAttributes", Resource = queueArn,
        }),
    });
}
