// Translated from behavioral/sqs/check_self_redrive_unlisted_in_the_queues_own_redrive_allow_policy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.self-redrive-unlisted-in-the-queues-own-redrive-allow-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SelfRedriveUnlistedInTheQueuesOwnRedriveAllowPolicyRejected
{
    private const string Check = "self-redrive-unlisted-in-the-queues-own-redrive-allow-policy-rejected";
    private const int MaxReceives = 2;

    /// <summary>
    /// A queue naming itself as its dead-letter queue is held to its own byQueue redrive allow
    /// policy: refused while the policy omits it, accepted once the policy lists it, after which the
    /// queue lists both the peer and itself as its dead-letter sources.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-dead-letter-queues.html
    /// </summary>
    [Test]
    [DisplayName("sqs.self-redrive-unlisted-in-the-queues-own-redrive-allow-policy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var (peerUrl, peerArn) = await Queue(ctx, sqs, "sim2real-selfallow-peer-");
        var (url, arn) = await Queue(ctx, sqs, "sim2real-selfallow-dlq-", new() { ["RedriveAllowPolicy"] = Allow(peerArn) });
        var toDlq = SqsFidelity.RedrivePolicy(arn, MaxReceives);
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = peerUrl, Attributes = new() { ["RedrivePolicy"] = toDlq } });
        var peerPolicy = await Redrive(sqs, peerUrl);
        Ensure(peerPolicy == (arn, MaxReceives), $"the listed peer's redrive policy read back as {peerPolicy}");

        Task<SetQueueAttributesResponse> SelfRedrive() =>
            sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["RedrivePolicy"] = toDlq } });

        var (code, msg) = await SqsFidelity.Refusal(SelfRedrive);
        Ensure(code == "InvalidParameterValue", $"unlisted self redrive refused with '{code}'");
        var head = $"Value RedrivePolicy(maxReceiveCount={MaxReceives}, deadLetterTargetArn=";
        const string tail =
            ") for parameter RedrivePolicy is invalid. Reason: The value for the dead-letter queue's " +
            "RedriveAllowPolicy attribute prevents you from completing this request.";
        Ensure(msg.StartsWith(head, StringComparison.Ordinal) && msg.EndsWith(tail, StringComparison.Ordinal),
            $"unlisted self redrive refused with message '{msg}'");
        var left = await Redrive(sqs, url);
        Ensure(left is null, $"the refused self redrive left a policy behind: {left}");

        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url, Attributes = new() { ["RedriveAllowPolicy"] = Allow(peerArn, arn) },
        });
        await SelfRedrive();
        var selfPolicy = await Redrive(sqs, url);
        Ensure(selfPolicy == (arn, MaxReceives), $"the self redrive accepted once listed read back as {selfPolicy}");

        HashSet<string> wantSources = [peerUrl, url];
        // A newly set redrive policy can take tens of seconds to show in the source listing.
        var deadline = FidelityTime.StartNew();
        var budget = Math.Min(150, Math.Max(ctx.TimeLeftSeconds - 30, 5));
        HashSet<string> got;
        while (!(got = await Sources(sqs, url)).SetEquals(wantSources) && deadline.Elapsed.TotalSeconds < budget)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(got.SetEquals(wantSources),
            $"dead-letter sources listed {got.Count} queue(s); peer listed {got.Contains(peerUrl)}, self listed {got.Contains(url)}");
    }

    private static async Task<(string Url, string Arn)> Queue(FidelityContext ctx, AmazonSQSClient sqs, string prefix, Dictionary<string, string>? attrs = null)
    {
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName(prefix), Attributes = attrs ?? [], Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.DropQueue(sqs, url));
        return (url, await SqsFidelity.QueueArn(sqs, url));
    }

    /// <summary><c>json.dumps({"redrivePermission": "byQueue", "sourceQueueArns": arns})</c>.</summary>
    private static string Allow(params string[] arns) =>
        $"{{\"redrivePermission\": \"byQueue\", \"sourceQueueArns\": [{string.Join(", ", arns.Select(a => $"\"{a}\""))}]}}";

    /// <summary>The queue's RedrivePolicy as (deadLetterTargetArn, maxReceiveCount), or null when it has none.</summary>
    private static async Task<(string? Arn, int? Max)?> Redrive(AmazonSQSClient sqs, string url)
    {
        var raw = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["RedrivePolicy"] }))
            .Attributes?.GetValueOrDefault("RedrivePolicy");
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        using var doc = System.Text.Json.JsonDocument.Parse(raw);
        var root = doc.RootElement;
        // json.loads(raw) == {"deadLetterTargetArn": arn, "maxReceiveCount": 2}: the count must be a JSON number.
        return (root.TryGetProperty("deadLetterTargetArn", out var a) ? a.GetString() : null,
            root.TryGetProperty("maxReceiveCount", out var m) && m.ValueKind == System.Text.Json.JsonValueKind.Number ? m.GetInt32() : null);
    }

    private static async Task<HashSet<string>> Sources(AmazonSQSClient sqs, string url)
    {
        HashSet<string> found = [];
        await foreach (var page in sqs.Paginators.ListDeadLetterSourceQueues(new ListDeadLetterSourceQueuesRequest { QueueUrl = url }).Responses)
        {
            found.UnionWith(page.QueueUrls ?? []);
        }

        return found;
    }
}
