// Translated from behavioral/sns__sqs/check_source_ip_deny_on_the_publisher_address_rejects_a_direct_send_yet_admits_sns_delivery.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.source-ip-deny-on-the-publisher-address-rejects-a-direct-send-yet-admits-sns-delivery</summary>
[Category("AwsEvaluationSuite")]
public sealed class SourceIpDenyOnThePublisherAddressRejectsADirectSendYetAdmitsSnsDelivery
{
    private const string Check = "source-ip-deny-on-the-publisher-address-rejects-a-direct-send-yet-admits-sns-delivery";

    private const int Attempts = 10;

    /// <summary>
    /// <c>ctx.ingress_cidrs()</c>: the addresses the check's requests reach the service from. The
    /// in-memory handler's requests arrive from loopback.
    /// </summary>
    private static readonly string[] IngressCidrs = ["127.0.0.1/32"];

    /// <summary>
    /// SNS sends to SQS from its own address: a queue policy denying the publisher's address refuses
    /// the publisher's direct SendMessage, yet the publisher's message published to SNS is delivered.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.source-ip-deny-on-the-publisher-address-rejects-a-direct-send-yet-admits-sns-delivery")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var caller = ctx.CallerArn;
        var partition = caller.Split(':')[1];
        var cidrs = IngressCidrs;
        var runId = Guid.NewGuid().ToString("N")[..10];

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-xsvc-ipq-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        var queueArn = await QueueArn(ctx, url);

        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-xsvc-ipt-"), Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));

        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url, Attributes = new() { ["Policy"] = Policy(partition, ctx.Account, queueArn, topicArn, cidrs) },
        });
        var subArn = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = queueArn,
            Attributes = new() { ["RawMessageDelivery"] = "true" }, ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = subArn }), "NotFound"));

        var (deniedBody, err, early) = await SendUntil(sqs, url, $"{runId}-direct", wantDenied: true);
        var (code, msg) = (err!.ErrorCode, err.Message);
        Ensure(code == "AccessDenied", $"a direct send from the publisher's address got {Py.Repr((code, msg))}, expected AccessDenied");
        // The principal and queue ARNs in the message are run-specific; only their shape is read.
        Ensure(msg.StartsWith("User: arn:", StringComparison.Ordinal) && msg.EndsWith(" with an explicit deny in a resource-based policy", StringComparison.Ordinal),
            $"a direct send from the publisher's address was not refused by a resource-based explicit deny: {Py.Repr(msg)}");
        Ensure(msg.Contains(" is not authorized to perform: sqs:sendmessage on resource: arn:", StringComparison.Ordinal),
            $"a direct send from the publisher's address was not refused for sqs:sendmessage on a queue: {Py.Repr(msg)}");

        var published = $"{runId}-via-topic";
        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = published });
        var seen = await AwaitBody(sqs, url, published);
        Ensure(!seen.Contains(deniedBody), $"the refused direct body {Py.Repr(deniedBody)} was delivered: {Py.Repr(seen)}");
        var stray = seen.ToHashSet();
        stray.ExceptWith(early);
        stray.Remove(published);
        Ensure(stray.Count == 0, $"the queue held bodies nobody sent: {Py.Repr(stray.Order(StringComparer.Ordinal).ToList())}");

        // Dropping only the address deny lets the identical direct send through.
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url, Attributes = new() { ["Policy"] = Policy(partition, ctx.Account, queueArn, topicArn, []) },
        });
        var (restored, _, _) = await SendUntil(sqs, url, $"{runId}-restored", wantDenied: false);
        await AwaitBody(sqs, url, restored);
    }

    private static string Policy(string partition, string account, string queueArn, string topicArn, string[] cidrs)
    {
        var statements = new JsonArray(new JsonObject
        {
            ["Sid"] = "TopicDelivers", ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "sns.amazonaws.com" },
            ["Action"] = "sqs:SendMessage", ["Resource"] = queueArn,
            ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = topicArn } },
        });
        if (cidrs.Length > 0)
        {
            statements.Add(new JsonObject
            {
                ["Sid"] = "NothingFromPublisherAddress", ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{account}:root", ["Service"] = "sns.amazonaws.com" },
                ["Action"] = "sqs:SendMessage", ["Resource"] = queueArn,
                ["Condition"] = new JsonObject
                {
                    ["IpAddress"] = new JsonObject { ["aws:SourceIp"] = new JsonArray(cidrs.Select(c => (JsonNode?)c).ToArray()) },
                },
            });
        }

        return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = statements }.ToJsonString();
    }

    /// <summary>Send fresh bodies until the stored policy is the one in force: (body, error, accepted).</summary>
    private static async Task<(string Body, AmazonSQSException? Error, List<string> Accepted)> SendUntil(
        AmazonSQSClient sqs, string url, string tag, bool wantDenied)
    {
        var accepted = new List<string>();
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

            // A queue policy change takes a short while to apply everywhere.
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 10)));
        }

        throw Fail(
            $"after {Attempts} sends the queue still {(wantDenied ? "accepted" : "refused")} " +
            $"SendMessage; accepted {Py.Repr(accepted)}");
    }

    /// <summary>Receive until <paramref name="body"/> arrives; every body seen on the way is returned too.</summary>
    private static async Task<List<string>> AwaitBody(AmazonSQSClient sqs, string url, string body, double budgetS = 90.0)
    {
        var seen = new List<string>();
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(budgetS))
        {
            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [])
            {
                seen.Add(m.Body);
                await sqs.DeleteMessageAsync(url, m.ReceiptHandle);
            }

            if (seen.Contains(body))
            {
                return seen;
            }
        }

        throw Fail($"{Py.Repr(body)} did not arrive within {budgetS:0}s; received {Py.Repr(seen)}");
    }
}
