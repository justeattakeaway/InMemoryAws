// Translated from behavioral/sqs/check_queue_policy_source_ip_condition_deny_rejects_send_outside_the_range.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json.Nodes;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.queue-policy-source-ip-condition-deny-rejects-send-outside-the-range</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueuePolicySourceIpConditionDenyRejectsSendOutsideTheRange
{
    private const string Check = "queue-policy-source-ip-condition-deny-rejects-send-outside-the-range";

    // A documentation range no caller of the public endpoint sends from.
    private const string Range = "198.51.100.0/24";
    private const int Attempts = 10;

    /// <summary>
    /// AddPermission grants with no condition; an aws:SourceIp limit is a policy set through
    /// SetQueueAttributes, and a NotIpAddress deny refuses a send from outside the range.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-creating-custom-policies-access-policy-examples.html
    /// </summary>
    [Test]
    [DisplayName("sqs.queue-policy-source-ip-condition-deny-rejects-send-outside-the-range")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var callerArn = ctx.CallerArn;
        var (outsideUrl, outsideArn) = await Queue(ctx, sqs, "sim2real-ipdeny-");
        var (insideUrl, insideArn) = await Queue(ctx, sqs, "sim2real-ipctl-");
        var runId = Guid.NewGuid().ToString("N")[..10];

        // AddPermission takes accounts and actions only, so the statement it writes has no condition.
        var label = $"grant{runId}";
        await sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = outsideUrl, Label = label, AWSAccountIds = [ctx.Account], Actions = ["SendMessage"],
        });
        var granted = (await Policy(sqs, outsideUrl))["Statement"]!.AsArray();
        var sids = granted.Select(s => s?["Sid"]?.GetValue<string>()).ToList();
        Ensure(sids.SequenceEqual([label]),
            $"AddPermission left statements [{string.Join(", ", sids.Select(s => $"'{s}'"))}], expected ['{label}']");
        Ensure(granted[0]!["Effect"]?.GetValue<string>() == "Allow" && !granted[0]!.AsObject().ContainsKey("Condition"),
            $"AddPermission wrote statement {granted[0]!.ToJsonString()}, expected an unconditional Allow");

        await sqs.SetQueueAttributesAsync(outsideUrl, new Dictionary<string, string> { ["Policy"] = IpDeny(callerArn, outsideArn, "NotIpAddress") });
        await sqs.SetQueueAttributesAsync(insideUrl, new Dictionary<string, string> { ["Policy"] = IpDeny(callerArn, insideArn, "IpAddress") });
        var stored = (await Policy(sqs, outsideUrl))["Statement"]!.AsArray();
        Ensure(stored.Count == 1 && JsonNode.DeepEquals(stored[0]!["Condition"],
                new JsonObject { ["NotIpAddress"] = new JsonObject { ["aws:SourceIp"] = Range } }),
            $"the uploaded policy reads back as {stored.ToJsonString()}");

        var (deniedBody, err, early) = await SendUntil(sqs, outsideUrl, $"{runId}-out", wantDenied: true);
        var got = (err!.ErrorCode, err.Message);
        var want = (
            "AccessDenied",
            $"User: {callerArn} is not authorized to perform: sqs:sendmessage on resource: " +
            $"{outsideArn} with an explicit deny in a resource-based policy");
        Ensure(got == want, $"a send from outside {Range} was refused with {got}, expected {want}");

        // The legal neighbour: the same deny keyed on IpAddress spares a caller outside the range.
        var controlBody = $"{runId}-in";
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = insideUrl, MessageBody = controlBody });
        Ensure((await Drain(sqs, insideUrl)).Contains(controlBody),
            $"the IpAddress-scoped deny queue did not deliver the control body '{controlBody}'");

        var arrived = await Drain(sqs, outsideUrl);
        Ensure(!arrived.Contains(deniedBody),
            $"the refused body '{deniedBody}' was delivered anyway; queue held [{string.Join(", ", arrived)}]");
        Ensure(arrived.ToHashSet().IsSubsetOf(early),
            $"the denying queue held bodies never accepted: [{string.Join(", ", arrived.Except(early).Order(StringComparer.Ordinal))}]");

        await sqs.SetQueueAttributesAsync(outsideUrl, new Dictionary<string, string> { ["Policy"] = "" });
        var (restoredBody, _, _) = await SendUntil(sqs, outsideUrl, $"{runId}-back", wantDenied: false);
        Ensure((await Drain(sqs, outsideUrl)).Contains(restoredBody),
            $"after the policy was cleared the send of '{restoredBody}' was not delivered");
    }

    private static async Task<(string Url, string Arn)> Queue(FidelityContext ctx, AmazonSQSClient sqs, string prefix)
    {
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName(prefix), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return (url, arn);
    }

    private static string IpDeny(string callerArn, string queueArn, string @operator) =>
        new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "SendOnlyFromRange",
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = callerArn },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
                ["Condition"] = new JsonObject { [@operator] = new JsonObject { ["aws:SourceIp"] = Range } },
            }),
        }.ToJsonString();

    private static async Task<JsonNode> Policy(AmazonSQSClient sqs, string url)
    {
        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes ?? [];
        Ensure(attrs.ContainsKey("Policy"), $"the queue reports no Policy attribute: {string.Join(", ", attrs)}");
        return JsonNode.Parse(attrs["Policy"])!;
    }

    /// <summary>Send fresh bodies until the policy in force is the one wanted: (body, error, accepted).</summary>
    private static async Task<(string Body, AmazonSQSException? Error, List<string> Accepted)> SendUntil(AmazonSQSClient sqs, string url, string tag, bool wantDenied)
    {
        List<string> accepted = [];
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var body = $"{tag}-{attempt}";
            try
            {
                await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body });
                accepted.Add(body);
                if (!wantDenied)
                {
                    return (body, null, accepted);
                }
            }
            catch (AmazonSQSException exc) when (exc.ErrorCode == "AccessDenied")
            {
                if (wantDenied)
                {
                    return (body, exc, accepted);
                }
            }

            // A policy change takes a short while to apply; back off before the next attempt.
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 10)));
        }

        throw Fail(
            $"after {Attempts} sends the queue still {(wantDenied ? "accepted" : "denied")} " +
            $"SendMessage; accepted bodies [{string.Join(", ", accepted.Select(b => $"'{b}'"))}]");
    }

    private static async Task<List<string>> Drain(AmazonSQSClient sqs, string url)
    {
        List<string> bodies = [];
        for (var i = 0; i < 5; i++)
        {
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
            foreach (var m in msgs)
            {
                bodies.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        return bodies;
    }
}
