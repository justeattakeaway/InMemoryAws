// Translated from behavioral/s3/check_directory_bucket_delete_with_a_stale_if_match_last_modified_time_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-delete-with-a-stale-if-match-last-modified-time-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDeleteWithAStaleIfMatchLastModifiedTimeRejected
{
    /// <summary>A directory bucket lives in one Availability Zone, named by an AZ ID that offers S3 Express One Zone.</summary>
    private static readonly Dictionary<string, string> ZoneForRegion = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az5",
        ["us-east-2"] = "use2-az2",
        ["us-west-2"] = "usw2-az3",
    };

    private const string NotHeld = "At least one of the pre-conditions you specified did not hold";

    /// <summary>
    /// A directory-bucket DeleteObject whose x-amz-if-match-last-modified-time is not the object's
    /// Last-Modified, earlier or later, is refused with 412, leaving the object; the exact timestamp deletes it.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-delete-with-a-stale-if-match-last-modified-time-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        if (!ZoneForRegion.TryGetValue(ctx.Region, out var zone))
        {
            throw Fail($"region {Py.Repr(ctx.Region)} has no S3 Express One Zone AZ ID in this check");
        }

        var control = ctx.S3Control;
        var data = ctx.S3;
        var bucket = $"{FidelityContext.UniqueName("sim2real-mtdel-")}--{zone}--x-s3";
        await S3Fidelity.CreateDirectoryBucketRaw(control, bucket, zone);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteDirectoryBucket(control, bucket));

        const string key = "ledger/entry-0001.json";
        var content = """{"entry": 1, "amount": "12.50"}"""u8.ToArray();
        var put = await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(content) });
        var meta = await data.GetObjectMetadataAsync(bucket, key);
        var modified = meta.LastModified!.Value;
        foreach (var (label, offset) in new[] { ("before", -1), ("after", 1) })
        {
            var shifted = modified + TimeSpan.FromMinutes(offset);
            var got = await S3Fidelity.ErrorWithStatus(
                () => data.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatchLastModifiedTime = shifted }),
                "expected a 412 refusal, the delete was accepted");
            Ensure(
                got == ("PreconditionFailed", 412, NotHeld),
                $"a delete conditioned on a Last-Modified one minute {label} the object's answered {S3Fidelity.Repr(got)}, " +
                $"expected ('PreconditionFailed', 412, {Py.Repr(NotHeld)})");
            var survivor = await data.GetObjectMetadataAsync(bucket, key);
            Ensure(
                survivor.ETag == put.ETag,
                $"after the refused delete (one minute {label}) the object's ETag is {Py.Repr(survivor.ETag)}, expected the written {Py.Repr(put.ETag)}");
            Ensure(
                survivor.LastModified == modified,
                $"the refused delete (one minute {label}) moved Last-Modified from {modified:o} to {survivor.LastModified:o}");
        }

        var removed = await data.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatchLastModifiedTime = modified });
        var code = (int)removed.HttpStatusCode;
        Ensure(code == 204, $"the delete conditioned on the exact Last-Modified answered {code}, expected 204");
        var error = await FidelityContext.CaptureError(() => data.GetObjectMetadataAsync(bucket, key));
        if (error is not null && (int)error.StatusCode != 404)
        {
            throw error.Exception;
        }

        Ensure(error is not null, "the object is still readable after the matching conditional delete");
    }
}
