// Translated from behavioral/s3/check_directory_bucket_abort_multipart_upload_discards_only_that_upload.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-abort-multipart-upload-discards-only-that-upload</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketAbortMultipartUploadDiscardsOnlyThatUpload
{
    /// <summary>Zone IDs that host S3 Express One Zone, per Region; a zone ID names the same place in every account.</summary>
    private static readonly Dictionary<string, string[]> ExpressZones = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["eu-west-1"] = ["euw1-az1", "euw1-az3"],
        ["ap-northeast-1"] = ["apne1-az1", "apne1-az4"],
    };

    private const string NoUploadMsg =
        "The specified multipart upload does not exist. The upload ID might be invalid, " +
        "or the multipart upload might have been aborted or completed.";

    /// <summary>
    /// Aborting one multipart upload in a `--x-s3` directory bucket discards that upload and its
    /// parts, while a sibling upload of the same key stays open and still completes into an object.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-abort-multipart-upload-discards-only-that-upload")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var control = ctx.S3Control;
        var data = ctx.S3;
        Ensure(ExpressZones.TryGetValue(ctx.Region, out var zones), $"no S3 Express One Zone zone IDs listed for region {Py.Repr(ctx.Region)}");
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, control, FidelityContext.UniqueName("sim2real-dbabort-"), zones);
        Ensure(bucket.EndsWith("--x-s3", StringComparison.Ordinal), $"directory bucket name {Py.Repr(bucket)} lacks the --x-s3 suffix");

        const string key = "staging/ledger.bin";
        var doomed = (await data.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(data, bucket, key, doomed));
        var kept = (await data.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(data, bucket, key, kept));
        Ensure(doomed != kept, "two CreateMultipartUpload calls returned the same UploadId");

        var doomedBody = S3Fidelity.RepeatText("discard-me:", 300);
        var keptBody = S3Fidelity.RepeatText("keep-me:", 400);
        await S3Fidelity.UploadPartETag(data, bucket, key, doomed, 1, doomedBody);
        var keptEtag = await S3Fidelity.UploadPartETag(data, bucket, key, kept, 1, keptBody);

        var listed = await S3Fidelity.OpenUploads(data, bucket, "staging/");
        Ensure(listed.ContainsKey(doomed) && listed.ContainsKey(kept), $"both uploads should be open before the abort; listed {listed.Count}");

        var aborted = await data.AbortMultipartUploadAsync(bucket, key, doomed);
        var status = (int)aborted.HttpStatusCode;
        Ensure(status == 204, $"AbortMultipartUpload answered HTTP {status}, expected 204");

        listed = await S3Fidelity.OpenUploads(data, bucket, "staging/");
        Ensure(!listed.ContainsKey(doomed), "the aborted upload is still listed by ListMultipartUploads");
        Ensure(listed.ContainsKey(kept), "aborting one upload removed its sibling of the same key from the listing");

        var got = await S3Fidelity.ClientError(
            () => data.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = doomed }),
            "expected a refusal, but the call succeeded");
        Ensure(got == ("NoSuchUpload", NoUploadMsg), $"ListParts on the aborted upload gave {S3Fidelity.Repr(got)}");

        got = await S3Fidelity.ClientError(
            () => S3Fidelity.UploadPartETag(data, bucket, key, doomed, 2, "late"u8.ToArray()),
            "expected a refusal, but the call succeeded");
        Ensure(got == ("NoSuchUpload", NoUploadMsg), $"UploadPart into the aborted upload gave {S3Fidelity.Repr(got)}");

        var parts = (await data.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = kept })).Parts ?? [];
        var seen = parts.Select(p => (p.PartNumber, p.Size)).ToList();
        Ensure(
            seen.SequenceEqual([(1, (long?)keptBody.Length)]),
            $"the sibling upload's parts changed after the abort: {string.Join(", ", seen.Select(p => $"({p.PartNumber}, {p.Size})"))}");

        await S3Fidelity.Complete(data, bucket, key, kept, S3Fidelity.Part(1, keptEtag));
        var body = await S3Fidelity.GetBytes(data, bucket, key);
        Ensure(
            body.SequenceEqual(keptBody),
            $"the completed object holds {body.Length} bytes starting {Py.Repr(body.Take(16).ToArray())}, " +
            $"expected the {keptBody.Length} bytes of the upload that was not aborted");
    }
}
