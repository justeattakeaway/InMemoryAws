// Translated from behavioral/s3/check_s3_objver_get_of_a_delete_marker_version_rejected_method_not_allowed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-get-of-a-delete-marker-version-rejected-method-not-allowed</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverGetOfADeleteMarkerVersionRejectedMethodNotAllowed
{
    /// <summary>
    /// GetObject with a delete marker's own version id is 405 MethodNotAllowed, flagged as a marker.
    ///
    /// Real S3 echoes the marker's own headers and its exact message on the refusal, not a 404 or an
    /// empty 200; the positive control confirms the version beneath the marker still reads.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-get-of-a-delete-marker-version-rejected-method-not-allowed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-dmget-");
        var puts = await SeedEstate(ctx, bucket);
        var marker = (await s3.DeleteObjectAsync(bucket, ArchiveKey)).VersionId;

        var (code, status, message) = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, ArchiveKey, r => r.VersionId = marker));
        Ensure(
            (code, message, status) == ("MethodNotAllowed", "The specified method is not allowed against this resource.", 405),
            "GET on a delete marker's version id must be MethodNotAllowed/405 with the exact AWS "
            + $"message; got {Py.Repr((code, message, status))}");
        // botocore keeps the refusal's headers; the .NET SDK doesn't, so the request is sent again over raw HTTP.
        var raw = await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, ArchiveKey, $"versionId={Uri.EscapeDataString(marker)}");
        var hdrs = new[] { "x-amz-delete-marker", "x-amz-version-id" }.Where(raw.Headers.ContainsKey).ToDictionary(h => h, h => raw.Headers[h]);
        Ensure(
            Py.Equal(hdrs, new Dictionary<string, string> { ["x-amz-delete-marker"] = "true", ["x-amz-version-id"] = marker }),
            $"the refusal must say it hit a delete marker and echo the marker's id; headers were {Py.Repr(hdrs)}");
        var body = await S3Fidelity.ReadBody(await S3Fidelity.GetObject(s3, bucket, ArchiveKey, r => r.VersionId = puts.Archive.VersionId));
        Ensure(
            body.AsSpan().SequenceEqual(ArchiveBody),
            $"positive control: the version beneath the marker is still readable by id; got {Py.Repr(body)}");
    }
}
