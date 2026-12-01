// Translated from behavioral/s3/check_s3_copy_object_source_if_match_mismatch_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-copy-object-source-if-match-mismatch-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CopyObjectSourceIfMatchMismatchRejected
{
    private const string Check = "s3-copy-object-source-if-match-mismatch-rejected";
    private const string SrcKey = "src/object.txt";
    private const string DstKey = "dst/object.txt";
    private static readonly (string, string) PreconditionFailed =
        ("PreconditionFailed", "At least one of the pre-conditions you specified did not hold");

    /// <summary>
    /// A cross-bucket CopyObject guarded by a mismatching CopySourceIfMatch is rejected with the
    /// exact PreconditionFailed message and mints no version in the versioned destination, while the
    /// same copy guarded by the source's real ETag succeeds and mints exactly one.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-copy-object-source-if-match-mismatch-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        (string, string)[] tags = [("sim2real-check", Check)];
        var srcBucket = await Bucket(ctx, "sim2real-scn-cif1-", tags: tags);
        var dstBucket = await Bucket(ctx, "sim2real-scn-cif2-", tags: tags);
        var body = "cross-bucket-copy-source-bytes"u8.ToArray();
        var etag = (await Put(s3, srcBucket, SrcKey, body)).ETag;
        var wrong = S3Fidelity.Md5ETag("not the source bytes"u8.ToArray());

        var refusal = await S3Fidelity.ClientError(
            () => s3.CopyObjectAsync(Copy(srcBucket, dstBucket, wrong)),
            "the call succeeded; real AWS rejects it");
        Ensure(
            refusal == PreconditionFailed,
            $"CopySourceIfMatch {Py.Repr(wrong)} does not match the source {Py.Repr(etag)}; expected {Py.Repr(PreconditionFailed)}, got {Py.Repr(refusal)}");
        var none = await AllVersions(s3, dstBucket);
        Ensure(none.Count == 0, $"a rejected copy must mint no version in the versioned destination; found {Py.Repr(none)}");

        var res = await s3.CopyObjectAsync(Copy(srcBucket, dstBucket, etag));
        Ensure(res.ETag == etag, $"the guarded copy with the real ETag must succeed with ETag {Py.Repr(etag)}; got {Py.Repr(res.ETag)}");
        var versions = await AllVersions(s3, dstBucket);
        Ensure(
            Py.Equal(versions, new[] { res.VersionId }),
            $"the guarded copy must mint exactly one version {Py.Repr(res.VersionId)} in the destination; found {Py.Repr(versions)}");
    }

    private static CopyObjectRequest Copy(string srcBucket, string dstBucket, string ifMatch) => new()
    {
        SourceBucket = srcBucket,
        SourceKey = SrcKey,
        DestinationBucket = dstBucket,
        DestinationKey = DstKey,
        ETagToMatch = ifMatch,
    };

    /// <summary><c>[v["VersionId"] for v in _all_versions(s3, bucket)]</c>: every version (not delete marker), every page.</summary>
    private static async Task<List<string>> AllVersions(IAmazonS3 s3, string bucket) =>
        [.. (await S3Fidelity.AllVersions(s3, bucket)).Versions.Select(v => v.VersionId)];
}
