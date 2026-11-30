// Translated from behavioral/s3/check_list_multipart_uploads_directory_bucket_without_its_zone_suffix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-multipart-uploads-directory-bucket-without-its-zone-suffix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListMultipartUploadsDirectoryBucketWithoutItsZoneSuffixRejected
{
    private const string Key = "staging/part-set.bin";

    /// <summary>
    /// ListMultipartUploads names a directory bucket only by its full base--zone-id--x-s3 name: the
    /// base name alone answers NoSuchBucket, while the full name lists the bucket's open upload.
    /// </summary>
    [Test]
    [DisplayName("s3.list-multipart-uploads-directory-bucket-without-its-zone-suffix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var data = ctx.S3;
        var bse = FidelityContext.UniqueName("sim2real-lmpz-");
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, ctx.S3Control, bse, S3Fidelity.ExpressZoneIds[ctx.Region]);

        var uploadId = (await data.InitiateMultipartUploadAsync(bucket, Key)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(data, bucket, Key, uploadId));
        var listed = await OpenUploads(data, bucket);
        Ensure(listed.SequenceEqual([(Key, uploadId)]), $"the full name listed {listed.Count} upload(s): {Repr(listed)}");

        var got = await S3Fidelity.ErrorPair(
            () => data.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bse }),
            "the request was accepted, expected a refusal");
        (string?, string?) expected = ("NoSuchBucket", "The specified bucket does not exist");
        Ensure(got == expected, $"the base name without its zone suffix was answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(expected)}");
        var again = await OpenUploads(data, bucket);
        Ensure(again.SequenceEqual([(Key, uploadId)]), $"after the refused list the full name listed {Repr(again)}");
    }

    private static async Task<List<(string Key, string UploadId)>> OpenUploads(IAmazonS3 s3, string bucket)
    {
        var listing = await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket });
        return [.. (listing.MultipartUploads ?? []).Select(u => (u.Key, u.UploadId))];
    }

    private static string Repr(IEnumerable<(string Key, string UploadId)> uploads) =>
        "[" + string.Join(", ", uploads.Select(u => $"({Py.Repr(u.Key)}, {Py.Repr(u.UploadId)})")) + "]";
}
