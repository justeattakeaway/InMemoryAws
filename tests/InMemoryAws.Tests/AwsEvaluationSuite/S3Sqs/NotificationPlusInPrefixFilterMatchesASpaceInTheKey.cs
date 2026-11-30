// Translated from behavioral/s3__sqs/check_notification_plus_in_prefix_filter_matches_a_space_in_the_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3Sqs;

/// <summary>s3__sqs.notification-plus-in-prefix-filter-matches-a-space-in-the-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class NotificationPlusInPrefixFilterMatchesASpaceInTheKey
{
    private const string Check = "notification-plus-in-prefix-filter-matches-a-space-in-the-key";

    // The filter writes the space of "year end/" as "+", the form the event key itself uses.
    private const string FilterPrefix = "year+end/";
    private const string SpaceKey = "year end/ledger.csv";
    private const string PlusKey = "year+end/ledger.csv";

    /// <summary>
    /// A "+" in a notification prefix filter stands for a space: a key with a space under that prefix
    /// notifies, while a key holding a literal "+" there does not.
    /// </summary>
    [Test]
    [DisplayName("s3__sqs.notification-plus-in-prefix-filter-matches-a-space-in-the-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = FidelityContext.UniqueName("sim2real-nsp");
        var queue = FidelityContext.UniqueName("sim2real-nsp");

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => S3Fidelity.NotificationDeleteQueue(sqs, url));
        var queueArn = await S3Fidelity.NotificationQueueArn(sqs, url);

        await S3NotificationRuleChecks.CreateNamedBucket(ctx, bucket, Check);

        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "s3.amazonaws.com" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
                ["Condition"] = new JsonObject
                {
                    ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = $"arn:aws:s3:::{bucket}" },
                    ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = ctx.Account },
                },
            }),
        };
        await sqs.SetQueueAttributesAsync(url, new Dictionary<string, string> { ["Policy"] = policy.ToJsonString() });
        await Configure(ctx, s3, bucket, queueArn);

        var stored = await S3Fidelity.StoredQueueRules(s3, bucket);
        var rules = S3Fidelity.FilterRulesOf(stored[0]);
        Ensure(
            rules.SequenceEqual([("Prefix", FilterPrefix)]),
            $"the stored filter rules are {Py.Repr(rules.Select(r => new Dictionary<string, object?> { ["Name"] = r.Name, ["Value"] = r.Value }).ToList())}, expected the prefix {Py.Repr(FilterPrefix)} as written");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = PlusKey, ContentBody = "literal plus" });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = SpaceKey, ContentBody = "space" });

        var seen = new List<string>();
        var start = FidelityTime.StartNew();
        var deadline = Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 90.0));
        while (!seen.Contains(SpaceKey))
        {
            Ensure(start.Elapsed.TotalSeconds < deadline, $"no event for {Py.Repr(SpaceKey)} arrived; keys seen were {Py.Repr(seen)}");
            seen.AddRange(await ObjectKeys(sqs, url));
        }

        var latency = start.Elapsed.TotalSeconds;

        // Hold the queue open well past the positive's own latency for the literal-plus key.
        var window = FidelityTime.StartNew();
        var windowEnd = Math.Max(10.0, 3 * latency);
        while (window.Elapsed.TotalSeconds < windowEnd)
        {
            seen.AddRange(await ObjectKeys(sqs, url));
        }

        Ensure(!seen.Contains(PlusKey), $"the key with a literal '+' matched the filter; keys seen were {Py.Repr(seen)}");
        Ensure(seen.ToHashSet().SetEquals([SpaceKey]), $"unexpected keys were delivered: {Py.Repr(seen)}");

        var listed = await S3CoreFidelity.ListAllKeys(s3, bucket);
        listed.Sort(StringComparer.Ordinal);
        Ensure(listed.SequenceEqual(new[] { PlusKey, SpaceKey }.Order(StringComparer.Ordinal)), $"the bucket holds {Py.Repr(listed)}");
    }

    /// <summary><c>_object_keys</c>: decoded object keys of the S3 records in one receive; test events carry none.</summary>
    private static async Task<List<string>> ObjectKeys(IAmazonSQS sqs, string url)
    {
        var received = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        var keys = new List<string>();
        foreach (var message in received.Messages ?? [])
        {
            if (JsonNode.Parse(message.Body) is JsonObject body && body["Records"] is JsonArray records)
            {
                // urllib.parse.unquote_plus
                keys.AddRange(records.OfType<JsonObject>().Select(r => WebUtility.UrlDecode(S3Fidelity.RecordKey(r))));
            }

            await sqs.DeleteMessageAsync(url, message.ReceiptHandle);
        }

        return keys;
    }

    /// <summary><c>_configure</c>: puts the notification, retrying while S3 cannot yet validate the new queue policy.</summary>
    private static async Task Configure(FidelityContext ctx, IAmazonS3 s3, string bucket, string queueArn)
    {
        var rule = S3Fidelity.QueueRule("space-prefix", queueArn, ["s3:ObjectCreated:Put"], ("prefix", FilterPrefix));
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => S3Fidelity.PutQueueRules(s3, bucket, [rule]));
            if (error is null)
            {
                return;
            }

            if (error.Code != "InvalidArgument" || attempt == 7 || ctx.TimeLeftSeconds < 60)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 16)));
        }
    }
}
