// Translated from behavioral/s3/check_restore_of_a_noncurrent_version_returns_no_elements_and_thaws_only_that_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-of-a-noncurrent-version-returns-no-elements-and-thaws-only-that-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreOfANoncurrentVersionReturnsNoElementsAndThawsOnlyThatVersion
{
    private const string Check = "restore-of-a-noncurrent-version-returns-no-elements-and-thaws-only-that-version";
    private const string Obj = "archive/report.csv";
    private const string StateMsg = "The operation is not valid for the object's storage class";

    /// <summary>
    /// RestoreObject naming a noncurrent archived version answers with no response elements and
    /// makes only that version's bytes readable; the current archived version stays refused.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_RestoreObject.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/restoring-objects.html
    /// </summary>
    [Test]
    [DisplayName("s3.restore-of-a-noncurrent-version-returns-no-elements-and-thaws-only-that-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check waits for the Expedited restore at most max(5 s, time_left() - 45 s), about 15 s under the runner's 60-second emulator budget, and an Expedited restore takes 1 minute at the fastest AWS documents (1-5 minutes)")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-rnv-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => Ignoring(() => s3.DeleteBucketAsync(bucket), "NoSuchBucket"));
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);

        var olderBody = Encoding.UTF8.GetBytes($"quarter,total\nq1,{bucket.Length}\n");
        var newerBody = Encoding.UTF8.GetBytes($"quarter,total\nq2,{bucket.Length * 3}\n");
        var older = await S3Fidelity.PutArchived(s3, bucket, Obj, olderBody);
        ctx.OnCleanup(() => RemoveVersion(s3, bucket, older.VersionId));
        var newer = await S3Fidelity.PutArchived(s3, bucket, Obj, newerBody);
        ctx.OnCleanup(() => RemoveVersion(s3, bucket, newer.VersionId));
        Ensure(older.VersionId != newer.VersionId, "two puts to one key shared a version id");

        var (started, startedHeaders) = await S3Fidelity.WithHeaders(s3, () => s3.RestoreObjectAsync(new RestoreObjectRequest
        {
            BucketName = bucket,
            Key = Obj,
            VersionId = older.VersionId,
            Days = 1,
            Tier = GlacierJobTier.Expedited,
        }));
        Ensure((int)started.HttpStatusCode == 202, $"starting the restore answered HTTP {(int)started.HttpStatusCode}, expected 202 Accepted");
        Ensure(Elements(started, startedHeaders) == "{}", $"the accepted restore returned response elements {Elements(started, startedHeaders)}");

        var ongoing = await RestoreOf(s3, bucket, older.VersionId);
        Ensure(ongoing == "ongoing-request=\"true\"", $"the restored version reads Restore {Py.Repr(ongoing)} right after the restore");
        var (current, currentRestore) = await S3Fidelity.HeadWithRestore(s3, bucket, Obj);
        Ensure(current.VersionId == newer.VersionId, "the current version changed");
        Ensure(currentRestore is null, $"the current version, never restored, carries Restore {Py.Repr(currentRestore)}");

        var marker = await Thawed(ctx, s3, bucket, older.VersionId);
        Ensure(marker.Contains("expiry-date=", StringComparison.Ordinal), $"a finished restore names no expiry: {Py.Repr(marker)}");
        using (var read = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Obj, VersionId = older.VersionId }))
        {
            var bytes = await S3Fidelity.ReadBody(read);
            Ensure(bytes.SequenceEqual(olderBody), "the restored version served other bytes");
            Ensure(read.StorageClass?.Value == "GLACIER", $"the restored copy reads StorageClass {Py.Repr(read.StorageClass?.Value)}, expected GLACIER");
        }

        var refusal = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, Obj), "expected a refusal, the call returned");
        Ensure(refusal == ("InvalidObjectState", StateMsg), $"GetObject of the current, still archived version answered {S3Fidelity.Repr(refusal)}");
        var still = await S3Fidelity.RestoreHeader(s3, bucket, Obj);
        Ensure(still is null, $"restoring the older version touched the current one: Restore {Py.Repr(still)}");

        var (again, againHeaders) = await S3Fidelity.WithHeaders(s3, () => s3.RestoreObjectAsync(new RestoreObjectRequest
        {
            BucketName = bucket,
            Key = Obj,
            VersionId = older.VersionId,
            Days = 2,
        }));
        Ensure((int)again.HttpStatusCode == 200, $"re-restoring a restored version answered HTTP {(int)again.HttpStatusCode}, expected 200");
        Ensure(Elements(again, againHeaders) == "{}", $"the re-issued restore returned response elements {Elements(again, againHeaders)}");
    }

    /// <summary>
    /// <c>_elements(resp)</c>: what a parsed RestoreObject response carries beyond its metadata
    /// (RequestCharged, RestoreOutputPath), as Python's <c>repr</c> of the dict.
    /// </summary>
    private static string Elements(RestoreObjectResponse response, Dictionary<string, string> headers)
    {
        var found = new List<string>();
        if (response.RequestCharged is not null)
        {
            found.Add($"'RequestCharged': {Py.Repr(response.RequestCharged.Value)}");
        }

        if (headers.TryGetValue("x-amz-restore-output-path", out var path))
        {
            found.Add($"'RestoreOutputPath': {Py.Repr(path)}");
            found.Add($"'x-amz-restore-output-path': {Py.Repr(path)}");
        }

        return "{" + string.Join(", ", found) + "}";
    }

    private static async Task<string?> RestoreOf(AmazonS3Client s3, string bucket, string versionId)
    {
        var (head, headers) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = Obj, VersionId = versionId }));
        _ = head;
        return headers.TryGetValue("x-amz-restore", out var restore) ? restore : null;
    }

    /// <summary><c>_thawed(ctx, s3, bucket, version)</c>: the version's Restore header once its restore finished.</summary>
    private static async Task<string> Thawed(FidelityContext ctx, AmazonS3Client s3, string bucket, string versionId)
    {
        var budget = Math.Max(5.0, Math.Min(900.0, ctx.TimeLeftSeconds - 45.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var marker = await RestoreOf(s3, bucket, versionId) ?? string.Empty;
            if (marker.Contains("ongoing-request=\"false\"", StringComparison.Ordinal))
            {
                return marker;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"restore unfinished after {budget:F0}s; Restore {Py.Repr(marker)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }
    }

    /// <summary><c>_remove_version(s3, bucket, version)</c>.</summary>
    private static Task RemoveVersion(AmazonS3Client s3, string bucket, string versionId) =>
        Ignoring(() => s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = Obj, VersionId = versionId }), "NoSuchBucket", "NoSuchVersion");

    private static async Task Ignoring(Func<Task> call, params string[] codes)
    {
        try
        {
            await call();
        }
        catch (AmazonS3Exception e) when (codes.Contains(e.ErrorCode))
        {
        }
    }
}
