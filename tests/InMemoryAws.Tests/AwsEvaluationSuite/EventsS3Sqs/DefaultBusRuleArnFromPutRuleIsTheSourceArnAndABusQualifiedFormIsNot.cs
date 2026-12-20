// Translated from behavioral/events__s3__sqs/check_default_bus_rule_arn_from_put_rule_is_the_source_arn_and_a_bus_qualified_form_is_not.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.S3.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using EventsTag = Amazon.EventBridge.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsS3Sqs;

/// <summary>events__s3__sqs.default-bus-rule-arn-from-put-rule-is-the-source-arn-and-a-bus-qualified-form-is-not</summary>
[Category("AwsEvaluationSuite")]
public sealed class DefaultBusRuleArnFromPutRuleIsTheSourceArnAndABusQualifiedFormIsNot
{
    private const string Check = "default-bus-rule-arn-from-put-rule-is-the-source-arn-and-a-bus-qualified-form-is-not";

    /// <summary>
    /// PutRule addressed by the default bus's ARN returns rule/&lt;name&gt;, and that ARN is the SourceArn
    /// of the S3 event it delivers; a queue policy naming rule/default/&lt;name&gt; admits nothing.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-use-resource-based.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/EventBridge.html
    /// </summary>
    [Test]
    [DisplayName("events__s3__sqs.default-bus-rule-arn-from-put-rule-is-the-source-arn-and-a-bus-qualified-form-is-not")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;

        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-xsvc-arnform-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await s3.PutBucketNotificationAsync(new PutBucketNotificationRequest { BucketName = bucket, EventBridgeConfiguration = new EventBridgeConfiguration() });

        var (exactUrl, exactArn) = await EventsFidelity.CreateQueue(ctx, "sim2real-xsvc-exact-", Check);
        var (qualifiedUrl, qualifiedArn) = await EventsFidelity.CreateQueue(ctx, "sim2real-xsvc-qual-", Check);

        var defaultBusArn = (await ev.DescribeEventBusAsync(new DescribeEventBusRequest { Name = "default" })).Arn;
        var partition = defaultBusArn.Split(':')[1];
        var rule = FidelityContext.UniqueName("sim2real-xsvc-arnform-");
        var pattern = new JsonObject
        {
            ["source"] = new JsonArray("aws.s3"),
            ["detail-type"] = new JsonArray("Object Created"),
            ["detail"] = new JsonObject { ["bucket"] = new JsonObject { ["name"] = new JsonArray(bucket) } },
        };
        var ruleArn = (await ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = defaultBusArn,
            EventPattern = pattern.ToJsonString(),
            Tags = [new EventsTag { Key = "sim2real", Value = Check }],
        })).RuleArn;
        ctx.OnCleanup(EventsFidelity.Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule }), "ResourceNotFoundException"));
        var expected = $"arn:{partition}:events:{ctx.Region}:{ctx.Account}:rule/{rule}";
        Ensure(ruleArn == expected, $"PutRule on the default bus by ARN returned {Py.Repr(ruleArn.Split(':')[^1])}, expected 'rule/{rule}'");
        var described = await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = rule });
        Ensure(
            described.Arn == ruleArn && described.EventBusName == "default",
            $"DescribeRule by bare name answered bus {Py.Repr(described.EventBusName)} and a {(described.Arn != ruleArn ? "different" : "matching")} ARN");

        var qualifiedForm = $"arn:{partition}:events:{ctx.Region}:{ctx.Account}:rule/default/{rule}";
        await Admit(sqs, exactUrl, exactArn, ruleArn);
        await Admit(sqs, qualifiedUrl, qualifiedArn, qualifiedForm);

        const string template = "{\"rule\": \"<aws.events.rule-arn>\", \"key\": <key>}";
        var targets = new[] { ("exact", exactArn), ("qualified", qualifiedArn) }
            .Select(t => new Target
            {
                Id = t.Item1,
                Arn = t.Item2,
                InputTransformer = new InputTransformer { InputPathsMap = new() { ["key"] = "$.detail.object.key" }, InputTemplate = template },
            })
            .ToList();
        var put = await ev.PutTargetsAsync(new PutTargetsRequest { Rule = rule, Targets = targets });
        Ensure(put.FailedEntryCount == 0, $"PutTargets refused: [{string.Join(", ", (put.FailedEntries ?? []).Select(f => $"{f.TargetId}: {f.ErrorCode} {f.ErrorMessage}"))}]");
        ctx.OnCleanup(EventsFidelity.Teardown(() => ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, Ids = ["exact", "qualified"] }), "ResourceNotFoundException"));

        var (latency, firstKeys, bodies) = await UploadUntilDelivered(ctx, bucket, exactUrl, "first");
        Ensure(
            bodies.All(b => (string?)b["rule"] == ruleArn),
            $"aws.events.rule-arn rendered {Py.Repr(bodies.Select(b => Tail((string?)b["rule"])).Distinct().Order(StringComparer.Ordinal).ToList())}, expected the ARN PutRule returned");
        Ensure(
            bodies.All(b => firstKeys.Contains((string?)b["key"] ?? string.Empty)),
            $"delivered keys {Py.Repr(bodies.Select(b => (string?)b["key"]).Order(StringComparer.Ordinal).ToList())} are not among {Py.Repr(firstKeys)}");

        var window = Math.Max(10.0, 3 * latency);
        var clock = FidelityTime.StartNew();
        var leaked = new List<JsonObject>();
        while (clock.Elapsed.TotalSeconds < window)
        {
            leaked.AddRange(await Drain(sqs, qualifiedUrl));
        }

        Ensure(leaked.Count == 0, $"{leaked.Count} message(s) reached the queue whose policy names rule/default/<name>");

        // Naming the ARN PutRule returned opens the same queue.
        await Admit(sqs, qualifiedUrl, qualifiedArn, ruleArn);
        var (_, secondKeys, secondBodies) = await UploadUntilDelivered(ctx, bucket, qualifiedUrl, "second");
        var keys = firstKeys.Concat(secondKeys).ToList();
        Ensure(secondBodies.All(b => (string?)b["rule"] == ruleArn), "the re-admitted queue received a rule-arn other than the one PutRule returned");
        Ensure(
            secondBodies.All(b => keys.Contains((string?)b["key"] ?? string.Empty)),
            $"re-admitted queue keys {Py.Repr(secondBodies.Select(b => (string?)b["key"]).Order(StringComparer.Ordinal).ToList())} are not among {Py.Repr(keys)}");
    }

    private static string? Tail(string? value) => value is null || value.Length <= 80 ? value : value[^80..];

    /// <summary><c>_admit(sqs, url, queue_arn, source_arn)</c>: lets EventBridge send to the queue only on behalf of the source ARN.</summary>
    private static Task Admit(IAmazonSQS sqs, string url, string queueArn, string sourceArn)
    {
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
                ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = sourceArn } },
            }),
        };
        return sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["Policy"] = policy.ToJsonString() } });
    }

    /// <summary><c>_drain(sqs, url)</c>.</summary>
    private static async Task<List<JsonObject>> Drain(IAmazonSQS sqs, string url)
    {
        var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        var output = new List<JsonObject>();
        foreach (var m in got.Messages ?? [])
        {
            output.Add(JsonNode.Parse(m.Body)!.AsObject());
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return output;
    }

    /// <summary><c>_upload_until_delivered</c>: upload fresh keys until one reaches the queue: (seconds to first arrival, keys, bodies).</summary>
    private static async Task<(double Latency, List<string> Keys, List<JsonObject> Bodies)> UploadUntilDelivered(
        FidelityContext ctx, string bucket, string url, string stem, int attempts = 8, double perAttemptS = 20.0)
    {
        var keys = new List<string>();
        var start = FidelityTime.StartNew();
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var key = $"{stem}-{attempt}.txt";
            keys.Add(key);
            await ctx.S3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "payload" });
            var until = start.Elapsed.TotalSeconds + perAttemptS;
            while (start.Elapsed.TotalSeconds < until)
            {
                var bodies = await Drain(ctx.Sqs, url);
                if (bodies.Count > 0)
                {
                    return (start.Elapsed.TotalSeconds, keys, bodies);
                }
            }
        }

        throw Fail($"none of {keys.Count} uploads reached the queue");
    }
}
