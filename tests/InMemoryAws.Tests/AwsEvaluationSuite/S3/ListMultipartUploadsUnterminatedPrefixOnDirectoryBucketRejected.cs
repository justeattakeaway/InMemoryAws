// Translated from behavioral/s3/check_list_multipart_uploads_unterminated_prefix_on_directory_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-multipart-uploads-unterminated-prefix-on-directory-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListMultipartUploadsUnterminatedPrefixOnDirectoryBucketRejected
{
    private const string Unterminated =
        "This bucket does not support a prefix that does not end in a delimiter. Specify a prefix path ending with a delimiter and try again.";

    /// <summary>S3 Express One Zone zone IDs in us-west-2, per the guide's Endpoints table.</summary>
    private static readonly string[] ExpressZoneIds = ["usw2-az1", "usw2-az3", "usw2-az4"];

    /// <summary>
    /// A directory bucket refuses ListMultipartUploads with a prefix that does not end in the
    /// delimiter, while the same prefix ending in "/" lists the open upload under it.
    /// </summary>
    [Test]
    [DisplayName("s3.list-multipart-uploads-unterminated-prefix-on-directory-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, ctx.S3Control, FidelityContext.UniqueName("sim2real-lmu-"), ExpressZoneIds);

        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, "reports/2024.csv")).UploadId;
        var listed = await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Prefix = "reports/" });
        var found = (listed.MultipartUploads ?? []).Select(u => (u.Key, u.UploadId == uploadId)).ToList();
        Ensure(found.SequenceEqual([("reports/2024.csv", true)]), $"Prefix='reports/' listed {found.Count} upload(s), expected the one open upload under it");

        foreach (var prefix in new[] { "reports", "reports/2024" })
        {
            var got = await S3Fidelity.ErrorPair(
                () => s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Prefix = prefix }),
                "expected a refusal, got uploads");
            Ensure(got == ("InvalidRequest", Unterminated), $"Prefix={Py.Repr(prefix)} gave {S3Fidelity.Repr(got)}, expected ('InvalidRequest', {Py.Repr(Unterminated)})");
        }

        var parts = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = "reports/2024.csv", UploadId = uploadId });
        Ensure(
            parts.UploadId == uploadId && (parts.Parts ?? []).Count == 0,
            "the open upload should still answer ListParts with no parts after the refused listings");
    }
}
