// Translated from behavioral/s3/check_mbes_get_on_a_delete_marker_version_is_method_not_allowed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-get-on-a-delete-marker-version-is-method-not-allowed</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesGetOnADeleteMarkerVersionIsMethodNotAllowed
{
    /// <summary>
    /// GetObject on a delete marker's version id is 405 MethodNotAllowed, not NoSuchKey.
    ///
    /// The error body names the refused Method and the ResourceType DeleteMarker, which the key-level
    /// 404 does not carry; the noncurrent data version beneath the marker still reads by its own id.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-get-on-a-delete-marker-version-is-method-not-allowed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "analytics");
        var service = Service(bucket);
        var key = $"{service}-file1.txt";
        var vid = await Put(s3, bucket, key, File1);
        var marker = await s3.DeleteObjectAsync(bucket, key);
        Ensure(
            marker.DeleteMarker == "true" && !string.IsNullOrEmpty(marker.VersionId),
            $"a plain delete must return the new marker's version id; got DeleteMarker={Py.Repr(marker.DeleteMarker)} VersionId={Py.Repr(marker.VersionId)}");

        // Positive control: the data version below the marker still reads.
        using (var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = vid }))
        {
            Ensure((await S3Fidelity.ReadBody(got)).SequenceEqual(File1), "the noncurrent version must still read back by id");
        }

        var (code, status, message) = await Error(() => s3.GetObjectAsync(bucket, key));
        Ensure(
            (code, status, message) == ("NoSuchKey", 404, NoSuchKeyMessage),
            $"the key itself must read NoSuchKey/404 'The specified key does not exist.'; got {Py.Repr(code)}/{status}/{Py.Repr(message)}");

        await Error(() => s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = marker.VersionId }));
        // botocore keeps the error document's other members; read the same request off the wire.
        var raw = await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, key, "versionId=" + Uri.EscapeDataString(marker.VersionId));
        var rawCode = raw.Member("Code");
        var rawMessage = raw.Member("Message");
        Ensure(
            (rawCode, raw.Status, rawMessage) == ("MethodNotAllowed", 405, "The specified method is not allowed against this resource."),
            $"a GET on a marker's version id is MethodNotAllowed/405 'The specified method is not allowed against this resource.'; got {Py.Repr(rawCode)}/{raw.Status}/{Py.Repr(rawMessage)}");
        Ensure(raw.Member("ResourceType") == "DeleteMarker", $"the error must name the resource type DeleteMarker; got {Py.Repr(raw.Member("ResourceType"))}");
        Ensure(raw.Member("Method") == "GET", $"the error must name the refused method GET; got {Py.Repr(raw.Member("Method"))}");
    }
}
