// Translated from behavioral/s3/check_s3_objver_get_of_a_key_behind_a_delete_marker_rejected_nosuchkey.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-get-of-a-key-behind-a-delete-marker-rejected-nosuchkey</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverGetOfAKeyBehindADeleteMarkerRejectedNosuchkey
{
    /// <summary>
    /// An unqualified GET of a key whose current version is a delete marker is NoSuchKey, carrying
    /// x-amz-delete-marker: true and the marker's version id — the control is a key that never
    /// existed, which is NoSuchKey with NO marker headers, and the version itself still reads by id.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-get-of-a-key-behind-a-delete-marker-rejected-nosuchkey")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-dmkey-", tags: [("sim2real", "true")]);
        var puts = await SeedEstate(ctx, bucket);
        var marker = (await s3.DeleteObjectAsync(bucket, ArchiveKey)).VersionId;

        var (code, status, msg) = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, ArchiveKey));
        Ensure(
            (code, status, msg) == ("NoSuchKey", 404, "The specified key does not exist."),
            $"got {Py.Repr((code, status, msg))}, want NoSuchKey/404/'The specified key does not exist.'");
        var hdrs = MarkerHeaders(await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, ArchiveKey));
        Ensure(
            Py.Equal(hdrs, new Dictionary<string, string> { ["x-amz-delete-marker"] = "true", ["x-amz-version-id"] = marker }),
            $"the 404 for a deleted key must carry the delete-marker flag and the marker's id; got {Py.Repr(hdrs)}");
        var (code2, status2, msg2) = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, "never_written.txt"));
        var hdrs2 = MarkerHeaders(await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, "never_written.txt"));
        Ensure(
            (code2, status2, msg2) == ("NoSuchKey", 404, "The specified key does not exist.") && hdrs2.Count == 0,
            $"a key that never existed is NoSuchKey with NO marker headers; got {Py.Repr((code2, status2, msg2, hdrs2))}");
        var body = await S3Fidelity.ReadBody(await S3Fidelity.GetObject(s3, bucket, ArchiveKey, r => r.VersionId = puts.Archive.VersionId));
        Ensure(body.AsSpan().SequenceEqual(ArchiveBody), $"positive control: the version is recoverable by id; got {Py.Repr(body)}");
    }
}
