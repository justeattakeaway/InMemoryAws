// Translated from behavioral/s3/check_shared_prefix_rules_with_disjoint_suffixes_route_each_key_to_its_own_queue.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.SQS;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.shared-prefix-rules-with-disjoint-suffixes-route-each-key-to-its-own-queue</summary>
[Category("AwsEvaluationSuite")]
public sealed class SharedPrefixRulesWithDisjointSuffixesRouteEachKeyToItsOwnQueue
{
    private const string Check = "shared-prefix-rules-with-disjoint-suffixes-route-each-key-to-its-own-queue";
    private const string Prefix = "scans/";
    private const string Event = "s3:ObjectCreated:*";

    /// <summary>
    /// Two rules for one event type may share a prefix when their suffixes cannot both match a key:
    /// the configuration is stored, and each new key reaches only the queue whose suffix it ends with.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/notification-how-to-filtering.html
    /// </summary>
    [Test]
    [DisplayName("s3.shared-prefix-rules-with-disjoint-suffixes-route-each-key-to-its-own-queue")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-sfx-");

        var tags = new Dictionary<string, string> { ["sim2real"] = Check };
        var (tiffUrl, tiffArn) = await S3Fidelity.GrantedEventQueue(ctx, "sim2real-sfx-tiff-", $"arn:aws:s3:::{bucket}", tags: tags);
        var (pdfUrl, pdfArn) = await S3Fidelity.GrantedEventQueue(ctx, "sim2real-sfx-pdf-", $"arn:aws:s3:::{bucket}", tags: tags);

        // ".tiff" and "f" both end "x.tiff", so these two rules overlap and must be refused.
        var got = await S3Fidelity.ClientError(
            () => S3Fidelity.PutQueueRules(s3, bucket, [Rule("tiff", tiffArn, ".tiff"), Rule("f", pdfArn, "f")]),
            "the notification configuration was accepted");
        var expected = (
            "InvalidArgument",
            "Configuration is ambiguously defined. Cannot have overlapping suffixes in two rules if the prefixes are overlapping for the same event type.");
        Ensure(got == expected, $"overlapping suffixes under one prefix were answered {S3Fidelity.Repr(got)}");

        await S3Fidelity.PutQueueRules(s3, bucket, [Rule("tiff", tiffArn, ".tiff"), Rule("pdf", pdfArn, ".pdf")]);
        var stored = await S3Fidelity.StoredQueueRules(s3, bucket);
        var byId = stored.ToDictionary(
            r => r.Id,
            r => (r.Queue, r.Events.Select(e => e.Value).ToList(), S3Fidelity.FilterRulesOf(r).ToDictionary(f => f.Name.ToLowerInvariant(), f => f.Value)));
        var want = new Dictionary<string, (string, List<string>, Dictionary<string, string>)>
        {
            ["tiff"] = (tiffArn, [Event], new() { ["prefix"] = Prefix, ["suffix"] = ".tiff" }),
            ["pdf"] = (pdfArn, [Event], new() { ["prefix"] = Prefix, ["suffix"] = ".pdf" }),
        };
        Ensure(Py.Equal(byId, want), $"the stored queue rules read back as {Py.Repr(byId)}");

        const string tiffKey = Prefix + "page-1.tiff";
        const string pdfKey = Prefix + "page-1.pdf";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = tiffKey, InputStream = new MemoryStream("II*\0"u8.ToArray()) });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = pdfKey, InputStream = new MemoryStream("%PDF-1.7\n"u8.ToArray()) });

        var seen = new Dictionary<string, List<string>> { ["tiff"] = [], ["pdf"] = [] };
        var urls = new Dictionary<string, string> { ["tiff"] = tiffUrl, ["pdf"] = pdfUrl };
        var wanted = new Dictionary<string, string> { ["tiff"] = tiffKey, ["pdf"] = pdfKey };
        var clock = FidelityTime.StartNew();
        var deadline = Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 90.0));
        while (!seen.All(q => q.Value.Contains(wanted[q.Key])))
        {
            Ensure(clock.Elapsed.TotalSeconds < deadline, $"deliveries by queue after the wait: {Py.Repr(seen)}");
            foreach (var (q, url) in urls)
            {
                seen[q].AddRange(await ObjectKeys(sqs, url));
            }
        }

        // A key routed to both queues would land within a few delivery latencies; keep reading.
        var latency = clock.Elapsed.TotalSeconds;
        var holdUntil = clock.Elapsed.TotalSeconds + Math.Min(Math.Max(10.0, 3 * latency), 60.0);
        while (clock.Elapsed.TotalSeconds < holdUntil)
        {
            foreach (var (q, url) in urls)
            {
                seen[q].AddRange(await ObjectKeys(sqs, url));
            }
        }

        Ensure(seen["tiff"].ToHashSet().SetEquals([tiffKey]), $"the .tiff queue received keys {Py.Repr(seen["tiff"])}");
        Ensure(seen["pdf"].ToHashSet().SetEquals([pdfKey]), $"the .pdf queue received keys {Py.Repr(seen["pdf"])}");
    }

    private static QueueConfiguration Rule(string id, string arn, string suffix) =>
        S3Fidelity.QueueRule(id, arn, [Event], ("prefix", Prefix), ("suffix", suffix));

    /// <summary><c>_object_keys(sqs, url)</c>: object keys of the records one receive returns (test events are dropped).</summary>
    private static async Task<List<string>> ObjectKeys(IAmazonSQS sqs, string url) =>
        [.. (await S3Fidelity.ReceiveEventRecords(sqs, url, 1)).Select(S3Fidelity.RecordKey)];
}
