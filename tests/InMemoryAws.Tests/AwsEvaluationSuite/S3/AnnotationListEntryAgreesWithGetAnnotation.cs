// Translated from behavioral/s3/check_annotation_list_entry_agrees_with_get_annotation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-list-entry-agrees-with-get-annotation</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationListEntryAgreesWithGetAnnotation
{
    /// <summary>
    /// Each ListObjectAnnotations entry carries the ETag, LastModified, size and replication status
    /// that GetObjectAnnotation reports, both surfaces advance ETag and LastModified on a rewrite, and
    /// an untouched sibling keeps both.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-list-entry-agrees-with-get-annotation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annagree-");

        const string key = "datasets/sensor-readings.parquet";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "PAR1-readings-PAR1" });
        var payloads = new Dictionary<string, byte[]>
        {
            ["calibration"] = "{\"offset\": 0.25, \"unit\": \"celsius\"}"u8.ToArray(),
            ["lineage"] = "source: station-7\nbatch: 2041\nreviewed: true\n"u8.ToArray(),
        };
        foreach (var (name, payload) in payloads)
        {
            await S3Fidelity.PutAnnotation(s3, bucket, key, name, payload);
        }

        var entries = await Listed(s3, bucket, key);
        var expectedNames = payloads.Keys.Order(StringComparer.Ordinal).ToList();
        var listedNames = entries.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(listedNames.SequenceEqual(expectedNames), $"listed annotations {Py.Repr(listedNames)}, expected {Py.Repr(expectedNames)}");
        var first = new Dictionary<string, (string? ETag, DateTime At)>();
        foreach (var name in payloads.Keys)
        {
            first[name] = await Agree(s3, bucket, key, name, entries[name], payloads[name]);
        }

        Ensure(first["calibration"].ETag != first["lineage"].ETag, "two different payloads were given one ETag");
        await AwaitServerClockPast(ctx, s3, bucket, first.Values.Max(v => v.At));

        var rewritten = "{\"offset\": -0.5, \"unit\": \"celsius\", \"rev\": 2}"u8.ToArray();
        await S3Fidelity.PutAnnotation(s3, bucket, key, "calibration", rewritten);
        var after = await Listed(s3, bucket, key);
        var afterNames = after.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(afterNames.SequenceEqual(expectedNames), $"the rewrite changed the listed names to {Py.Repr(afterNames)}");
        var (newEtag, gotAt) = await Agree(s3, bucket, key, "calibration", after["calibration"], rewritten);
        Ensure(newEtag != first["calibration"].ETag, "rewriting the payload left the annotation's ETag unchanged");
        var listedAt = WholeSecond(after["calibration"].LastModified!.Value);
        Ensure(
            listedAt > first["calibration"].At,
            $"the rewritten annotation lists LastModified {listedAt:u}, not after its first write at {first["calibration"].At:u}");
        Ensure(
            gotAt > first["calibration"].At,
            $"GetObjectAnnotation reports LastModified {gotAt:u} for the rewrite, not after its first write at {first["calibration"].At:u}");
        var (keptEtag, keptAt) = await Agree(s3, bucket, key, "lineage", after["lineage"], payloads["lineage"]);
        Ensure(keptEtag == first["lineage"].ETag, "rewriting one annotation changed the ETag of its sibling");
        Ensure(
            keptAt == first["lineage"].At,
            $"rewriting one annotation moved its sibling's LastModified from {first["lineage"].At:u} to {keptAt:u}");
    }

    /// <summary><c>_listed(s3, bucket, key)</c>: every annotation entry on the object, by name, across all pages.</summary>
    private static async Task<Dictionary<string, AnnotationEntry>> Listed(IAmazonS3 s3, string bucket, string key)
    {
        var entries = new Dictionary<string, AnnotationEntry>(StringComparer.Ordinal);
        string? token = null;
        while (true)
        {
            var page = await s3.ListObjectAnnotationsAsync(new ListObjectAnnotationsRequest { BucketName = bucket, Key = key, ContinuationToken = token });
            foreach (var entry in page.Annotations ?? [])
            {
                Ensure(!entries.ContainsKey(entry.AnnotationName), $"{Py.Repr(entry.AnnotationName)} listed twice");
                entries[entry.AnnotationName] = entry;
            }

            token = page.NextContinuationToken;
            if (string.IsNullOrEmpty(token))
            {
                return entries;
            }
        }
    }

    /// <summary><c>_whole_second(when)</c>: a timestamp truncated to the second, the precision both surfaces share.</summary>
    private static DateTime WholeSecond(DateTime when) => new(when.Ticks - (when.Ticks % TimeSpan.TicksPerSecond), when.Kind);

    /// <summary>
    /// <c>_await_server_clock_past(ctx, s3, bucket, instant)</c>: polls HeadBucket until the service's
    /// clock reads a later second than <paramref name="instant"/>. The service's clock is the cloud's,
    /// which the check reads as <see cref="FidelityTime.UtcNow"/> in place of the Date header.
    /// </summary>
    private static async Task AwaitServerClockPast(FidelityContext ctx, IAmazonS3 s3, string bucket, DateTime instant)
    {
        var left = ctx.TimeLeftSeconds;
        var deadline = FidelityTime.StartNew();
        var budget = TimeSpan.FromSeconds(Math.Max(5.0, Math.Min(20.0, left - 30.0)));
        while (true)
        {
            await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket });
            var now = WholeSecond(FidelityTime.UtcNow.UtcDateTime);
            if (now > instant.ToUniversalTime())
            {
                return;
            }

            Ensure(deadline.Elapsed < budget, $"the service clock stayed at {now:u}, not past {instant:u}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(0.5));
        }
    }

    /// <summary>
    /// <c>_agree(...)</c>: the list entry and GetObjectAnnotation describe the same stored payload.
    /// Returns its ETag and its LastModified to the second.
    /// </summary>
    private static async Task<(string? ETag, DateTime At)> Agree(IAmazonS3 s3, string bucket, string key, string name, AnnotationEntry entry, byte[] payload)
    {
        var (body, got) = await S3Fidelity.ReadAnnotation(s3, bucket, key, name);
        Ensure(body.SequenceEqual(payload), $"{Py.Repr(name)} read back {Py.Repr(body)}, expected {Py.Repr(payload)}");
        Ensure(entry.ETag == got.ETag, $"{Py.Repr(name)}: listed ETag {Py.Repr(entry.ETag)} differs from the Get ETag {Py.Repr(got.ETag)}");
        var listedAt = WholeSecond(entry.LastModified!.Value.ToUniversalTime());
        var gotAt = WholeSecond(got.LastModified!.Value.ToUniversalTime());
        Ensure(listedAt == gotAt, $"{Py.Repr(name)}: listed LastModified {listedAt:u} differs from Get {gotAt:u}");
        Ensure(
            entry.Size == got.ContentLength && got.ContentLength == payload.Length,
            $"{Py.Repr(name)}: listed Size {Py.Repr(entry.Size)}, Get ContentLength {Py.Repr(got.ContentLength)}, payload length {payload.Length}");
        var listedReplication = Convert.ToString(entry.ReplicationStatus, System.Globalization.CultureInfo.InvariantCulture);
        var gotReplication = Convert.ToString(got.ReplicationStatus, System.Globalization.CultureInfo.InvariantCulture);
        Ensure(
            listedReplication == gotReplication,
            $"{Py.Repr(name)}: listed ReplicationStatus {Py.Repr(listedReplication)} differs from Get {Py.Repr(gotReplication)}");
        return (got.ETag, gotAt);
    }
}
