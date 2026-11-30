// Translated from behavioral/s3/check_directory_bucket_delete_with_one_unmet_condition_of_three_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-delete-with-one-unmet-condition-of-three-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDeleteWithOneUnmetConditionOfThreeRejected
{
    /// <summary>The bucket name embeds an AZ ID where S3 Express One Zone runs in the Region.</summary>
    private static readonly Dictionary<string, string> ZoneId = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az5",
        ["us-east-2"] = "use2-az2",
        ["us-west-2"] = "usw2-az3",
    };

    private const string Unmet = "At least one of the pre-conditions you specified did not hold";

    /// <summary>
    /// Directory-bucket DeleteObject combines If-Match, size and Last-Modified conditions: with any
    /// one of the three unmet and the other two met it is refused with 412; with all three met it deletes.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-delete-with-one-unmet-condition-of-three-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        if (!ZoneId.TryGetValue(ctx.Region, out var zone))
        {
            throw Fail($"no S3 Express One Zone AZ ID is known here for region {Py.Repr(ctx.Region)}");
        }

        var control = ctx.S3Control;
        var data = ctx.S3;
        var bucket = $"{FidelityContext.UniqueName("sim2real-c3del-")}--{zone}--x-s3";
        await S3Fidelity.CreateDirectoryBucketRaw(control, bucket, zone);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteDirectoryBucket(control, bucket));

        const string key = "images/thumb-01.raw";
        byte[] first = [0, 1, 2, .. " first revision"u8];
        byte[] second = [0, 1, 2, .. " second revision"u8];
        var oldEtag = (await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(first) })).ETag;
        var newEtag = (await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(second) })).ETag;
        Ensure(newEtag != oldEtag, $"overwriting the object kept its ETag {Py.Repr(newEtag)}");
        var current = await data.GetObjectMetadataAsync(bucket, key);
        Ensure(current.ETag == newEtag, $"HeadObject ETag {Py.Repr(current.ETag)}, expected {Py.Repr(newEtag)}");

        var modified = current.LastModified!.Value;
        var cases = new (string What, string IfMatch, long Size, DateTime Modified)[]
        {
            ("If-Match named the overwritten ETag", oldEtag, second.Length, modified),
            ("x-amz-if-match-size was one byte short", newEtag, second.Length - 1, modified),
            ("x-amz-if-match-last-modified-time was a minute late", newEtag, second.Length, modified + TimeSpan.FromMinutes(1)),
        };
        foreach (var (what, ifMatch, size, when) in cases)
        {
            var got = await S3Fidelity.ErrorWithStatus(
                () => data.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatch = ifMatch, IfMatchSize = size, IfMatchLastModifiedTime = when }),
                "the delete with an unmet condition was accepted");
            Ensure(
                got == ("PreconditionFailed", 412, Unmet),
                $"a delete whose other two conditions matched but whose {what} answered {S3Fidelity.Repr(got)}, " +
                $"expected ('PreconditionFailed', 412, {Py.Repr(Unmet)})");
            var body = await S3Fidelity.GetBytes(data, bucket, key);
            Ensure(body.SequenceEqual(second), $"after the refused delete ({what}) the object reads {Py.Repr(body)}, expected {Py.Repr(second)}");
        }

        var ok = await data.DeleteObjectAsync(new DeleteObjectRequest
        {
            BucketName = bucket,
            Key = key,
            IfMatch = newEtag,
            IfMatchSize = second.Length,
            IfMatchLastModifiedTime = modified,
        });
        Ensure((int)ok.HttpStatusCode == 204, $"the delete with all three conditions met answered {(int)ok.HttpStatusCode}");
        var left = await S3CoreFidelity.ListAllKeys(data, bucket);
        Ensure(left.Count == 0, $"the bucket still lists {Py.Repr(left)} after the fully matched delete");
    }
}
