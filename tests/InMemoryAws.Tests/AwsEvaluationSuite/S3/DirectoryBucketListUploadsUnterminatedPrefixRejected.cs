// Translated from behavioral/s3/check_directory_bucket_list_uploads_unterminated_prefix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-list-uploads-unterminated-prefix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketListUploadsUnterminatedPrefixRejected
{
    private const string UnterminatedMessage =
        "This bucket does not support a prefix that does not end in a delimiter. Specify a prefix path ending with a delimiter and try again.";

    /// <summary>
    /// A directory bucket refuses ListMultipartUploads with a Prefix that does not end in '/',
    /// with or without a Delimiter, while the same prefix ending in '/' lists the open upload.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-list-uploads-unterminated-prefix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var data = ctx.S3;
        var bucket = await S3Fidelity.DirectoryBucket(ctx, ctx.S3Control, "sim2real-dbpfx-");

        const string key = "inbox/batch-07.json";
        var uploadId = (await data.InitiateMultipartUploadAsync(bucket, key)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(data, bucket, key, uploadId));

        var listed = await data.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Prefix = "inbox/" });
        var found = (listed.MultipartUploads ?? []).Select(u => (u.Key, u.UploadId == uploadId)).ToList();
        Ensure(found.SequenceEqual([(key, true)]), $"Prefix 'inbox/' listed {Py.Repr(found.Select(f => $"({f.Key}, {f.Item2})").ToList())}, expected the one open upload");

        var got = await S3Fidelity.ErrorPair(
            () => data.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Prefix = "inbox" }),
            "expected the listing to be refused, but it answered");
        Ensure(got == ("InvalidRequest", UnterminatedMessage), $"Prefix 'inbox' gave {S3Fidelity.Repr(got)}");

        got = await S3Fidelity.ErrorPair(
            () => data.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Prefix = "inbox", Delimiter = "/" }),
            "expected the listing to be refused, but it answered");
        Ensure(got == ("InvalidRequest", UnterminatedMessage), $"Prefix 'inbox' with Delimiter '/' gave {S3Fidelity.Repr(got)}");

        var parts = await data.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId });
        Ensure((parts.Parts ?? []).Count == 0, $"the refused listings changed the upload: {Py.Repr(parts.Parts?.Select(p => p.PartNumber).ToList())}");
        var again = await data.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Prefix = "inbox/" });
        var ids = (again.MultipartUploads ?? []).Select(u => u.UploadId).ToList();
        Ensure(ids.SequenceEqual([uploadId]), $"after the refusals, Prefix 'inbox/' listed {ids.Count} upload(s), expected 1");
    }
}
