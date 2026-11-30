// Translated from behavioral/s3/check_s3_objver_get_object_attributes_on_a_delete_marker_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-get-object-attributes-on-a-delete-marker-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverGetObjectAttributesOnADeleteMarkerRejected
{
    /// <summary>
    /// GetObjectAttributes on a delete marker's own version id is 405 MethodNotAllowed with the marker
    /// headers, not ObjectSize 0 from a metadata lookup; the positive control reads the version beneath.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-get-object-attributes-on-a-delete-marker-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-dmgoa-");
        var puts = await SeedEstate(ctx, bucket);
        var marker = (await s3.DeleteObjectAsync(bucket, ArchiveKey)).VersionId;

        var (code, status, message) = await S3Fidelity.BotoError(() => s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = ArchiveKey,
            VersionId = marker,
            ObjectAttributes = [ObjectAttributes.ObjectSize],
        }));
        Ensure(
            (code, message, status) == ("MethodNotAllowed", MethodNotAllowedMessage, 405),
            $"GetObjectAttributes on a delete marker must be MethodNotAllowed/405 with {Py.Repr(MethodNotAllowedMessage)}; "
            + $"got {Py.Repr((code, message, status))}");
        // botocore keeps the refusal's headers; the .NET SDK doesn't, so the request is sent again over raw HTTP.
        var raw = await S3Fidelity.RawObject(
            ctx, HttpMethod.Get, bucket, ArchiveKey, $"attributes&versionId={Uri.EscapeDataString(marker)}",
            new Dictionary<string, string> { ["x-amz-object-attributes"] = "ObjectSize" });
        var hdrs = new[] { "x-amz-delete-marker", "x-amz-version-id" }.Where(raw.Headers.ContainsKey).ToDictionary(h => h, h => raw.Headers[h]);
        Ensure(raw.Header("x-amz-delete-marker") == "true", $"headers were {Py.Repr(hdrs)}");
        var ok = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = ArchiveKey,
            VersionId = puts.Archive.VersionId,
            ObjectAttributes = [ObjectAttributes.ObjectSize],
        });
        Ensure(ok.ObjectSize == ArchiveBody.Length, $"positive control: the real version reports its size; got {Py.Repr(ok.ObjectSize)}");
    }

    private const string MethodNotAllowedMessage = "The specified method is not allowed against this resource.";
}
