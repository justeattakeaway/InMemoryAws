// Translated from behavioral/s3__sqs/check_source_ip_deny_on_the_uploader_address_rejects_a_direct_send_yet_admits_the_object_created_event.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3Sqs;

/// <summary>s3__sqs.source-ip-deny-on-the-uploader-address-rejects-a-direct-send-yet-admits-the-object-created-event</summary>
[Category("AwsEvaluationSuite")]
public sealed class SourceIpDenyOnTheUploaderAddressRejectsADirectSendYetAdmitsTheObjectCreatedEvent
{
    private const string Check = "source-ip-deny-on-the-uploader-address-rejects-a-direct-send-yet-admits-the-object-created-event";
    private const int MaxSends = 10;

    /// <summary>
    /// S3 sends its event notifications from its own address: a queue policy denying the uploader's
    /// address refuses the uploader's direct SendMessage, yet the upload's ObjectCreated event arrives.
    /// Reference: https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_condition-keys.html
    /// </summary>
    [Test]
    [DisplayName("s3__sqs.source-ip-deny-on-the-uploader-address-rejects-a-direct-send-yet-admits-the-object-created-event")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        // The check reads only the partition off sts.get_caller_identity(); the account is ctx.Account.
        const string partition = "aws";
        var uploader = IngressCidrs();
        var key = $"uploads/{Guid.NewGuid():N}.txt";

        var (url, queueArn) = await EventsFidelity.CreateQueue(ctx, "sim2real-xsvc-s3ip-", Check);
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-xsvc-s3ip-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await SetPolicy(sqs, url, Doc(partition, ctx.Account, queueArn, bucket, uploader));

        var (refused, err, early) = await ProbeSends(sqs, url, "direct", expectRefusal: true);
        var (code, msg) = (err!.ErrorCode, err.Message);
        Ensure(code == "AccessDenied", $"the uploader's direct send got ({Py.Repr(code)}, {Py.Repr(msg)}), expected AccessDenied");
        // The principal and queue ARNs in the message are run-specific; only their shape is read.
        Ensure(
            msg.StartsWith("User: arn:", StringComparison.Ordinal) && msg.EndsWith(" with an explicit deny in a resource-based policy", StringComparison.Ordinal),
            $"the uploader's direct send was not refused by a resource-based explicit deny: {Py.Repr(msg)}");
        Ensure(
            msg.Contains(" is not authorized to perform: sqs:sendmessage on resource: arn:", StringComparison.Ordinal),
            $"the uploader's direct send was not refused for sqs:sendmessage on a queue: {Py.Repr(msg)}");

        await s3.PutBucketNotificationAsync(new PutBucketNotificationRequest
        {
            BucketName = bucket,
            QueueConfigurations = [new QueueConfiguration { Queue = queueArn, Events = [EventType.ObjectCreatedPut] }],
        });
        ctx.OnCleanup(EventsFidelity.Teardown(() => s3.PutBucketNotificationAsync(new PutBucketNotificationRequest { BucketName = bucket }), "NoSuchBucket"));

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "address deny" });
        var read = await DrainUntil(sqs, url, b => CreatedKeys(b).Contains(("ObjectCreated:Put", key)));
        var events = read.Where(b => CreatedKeys(b).Contains(("ObjectCreated:Put", key))).ToList();
        Ensure(events.Count == 1, $"expected one ObjectCreated:Put for {Py.Repr(key)}, read {Py.Repr(read)}");
        Ensure(!read.Contains(refused), $"the refused direct body {Py.Repr(refused)} was delivered: {Py.Repr(read)}");
        var unexplained = read.Where(b => !events.Contains(b) && !early.Contains(b) && !IsTestEvent(b)).ToList();
        Ensure(unexplained.Count == 0, $"the queue held bodies no open path sent: {Py.Repr(unexplained)}");

        // Lifting only the address deny lets the identical direct send through.
        await SetPolicy(sqs, url, Doc(partition, ctx.Account, queueArn, bucket, []));
        var (accepted, _, _) = await ProbeSends(sqs, url, "after", expectRefusal: false);
        await DrainUntil(sqs, url, b => b == accepted);
    }

    /// <summary>
    /// <c>ctx.ingress_cidrs()</c>: the CIDRs the service sees this runner's requests arrive from.
    /// The context has no equivalent; in-process requests come from loopback.
    /// </summary>
    private static List<string> IngressCidrs() => ["127.0.0.1/32"];

    private static Task SetPolicy(IAmazonSQS sqs, string url, string policy) =>
        sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["Policy"] = policy } });

    /// <summary><c>_doc(partition, account, queue_arn, bucket, refuse)</c>.</summary>
    private static string Doc(string partition, string account, string queueArn, string bucket, List<string> refuse)
    {
        var body = new JsonArray(new JsonObject
        {
            ["Sid"] = "BucketNotifies",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "s3.amazonaws.com" },
            ["Action"] = "sqs:SendMessage",
            ["Resource"] = queueArn,
            ["Condition"] = new JsonObject
            {
                ["ArnLike"] = new JsonObject { ["aws:SourceArn"] = $"arn:{partition}:s3:::{bucket}" },
                ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = account },
            },
        });
        if (refuse.Count > 0)
        {
            body.Add(new JsonObject
            {
                ["Sid"] = "UploaderAddressRefused",
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{account}:root", ["Service"] = "s3.amazonaws.com" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
                ["Condition"] = new JsonObject { ["IpAddress"] = new JsonObject { ["aws:SourceIp"] = new JsonArray([.. refuse.Select(c => (JsonNode)c)]) } },
            });
        }

        return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = body }.ToJsonString();
    }

    /// <summary><c>_probe_sends</c>: direct sends until the newest queue policy governs them: (body, error, accepted).</summary>
    private static async Task<(string Body, AmazonSQSException? Error, List<string> Passed)> ProbeSends(IAmazonSQS sqs, string url, string label, bool expectRefusal)
    {
        var passed = new List<string>();
        for (var i = 0; i < MaxSends; i++)
        {
            var body = $"{label}-{i}";
            try
            {
                await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body });
                passed.Add(body);
                if (!expectRefusal)
                {
                    return (body, null, passed);
                }
            }
            catch (AmazonSQSException ex)
            {
                if (ex.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                if (expectRefusal)
                {
                    return (body, ex, passed);
                }
            }

            // The policy write reaches every queue host after a short spread.
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(1 << i, 10)));
        }

        throw Fail($"{MaxSends} direct sends never found the queue {(expectRefusal ? "refusing" : "accepting")}; accepted {Py.Repr(passed)}");
    }

    /// <summary><c>_drain_until</c>: receive and delete until a body satisfies <paramref name="match"/>; returns all bodies read.</summary>
    private static async Task<List<string>> DrainUntil(IAmazonSQS sqs, string url, Func<string, bool> match, double budgetS = 120.0)
    {
        var read = new List<string>();
        var clock = FidelityTime.StartNew();
        while (clock.Elapsed.TotalSeconds < budgetS)
        {
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });
            foreach (var m in resp.Messages ?? [])
            {
                read.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }

            if (read.Any(match))
            {
                return read;
            }
        }

        throw Fail($"no matching body within {budgetS:F0}s; read {Py.Repr(read)}");
    }

    /// <summary><c>_created_keys(body)</c>: (eventName, key) of each S3 record in a notification body.</summary>
    private static List<(string? EventName, string? Key)> CreatedKeys(string body)
    {
        try
        {
            if (JsonNode.Parse(body) is not JsonObject root || root["Records"] is not JsonArray records)
            {
                return [];
            }

            return [.. records.OfType<JsonObject>().Where(r => r.ContainsKey("s3"))
                .Select(r => ((string?)r["eventName"], (string?)r["s3"]?["object"]?["key"]))];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary><c>_is_test_event(body)</c>.</summary>
    private static bool IsTestEvent(string body)
    {
        try
        {
            return JsonNode.Parse(body) is JsonObject root && (string?)root["Event"] == "s3:TestEvent";
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
