// Translated from behavioral/s3/check_legal_hold_read_through_a_delete_marker_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.legal-hold-read-through-a-delete-marker-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LegalHoldReadThroughADeleteMarkerRejected
{
    private const string Check = "legal-hold-read-through-a-delete-marker-rejected";
    private const string Key = "records/contract.txt";

    /// <summary>
    /// With a delete marker as its current version, a key's versionless legal-hold read is refused,
    /// while the held version underneath still reads ON by id and again once the marker is removed.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-lock.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/DeleteMarker.html
    /// </summary>
    [Test]
    [DisplayName("s3.legal-hold-read-through-a-delete-marker-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lhdm-", objectLockEnabled: true);
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var put = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            InputStream = new MemoryStream("signed terms\n"u8.ToArray()),
            ObjectLockLegalHoldStatus = ObjectLockLegalHoldStatus.On,
        });
        var held = put.VersionId;
        ctx.OnCleanup(() => DropVersion(s3, bucket, held, isHeld: true));
        var control = await Hold(s3, bucket, null);
        Ensure(control == "ON", $"the held object's versionless legal-hold read gave {ReprHold(control)}");

        var removed = await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = Key });
        Ensure(removed.DeleteMarker == "true", $"a versionless delete under a legal hold did not add a delete marker: {Py.Repr(removed.DeleteMarker)}");
        var marker = removed.VersionId;
        ctx.OnCleanup(() => DropVersion(s3, bucket, marker, isHeld: false));
        var error = await S3Fidelity.Error(() => Hold(s3, bucket, null), "the call should have been refused but returned a legal hold");
        var got = (error.Code, error.Message);
        Ensure(
            got == ("MethodNotAllowed", "The specified method is not allowed against this resource."),
            $"the legal-hold read through the delete marker answered {S3Fidelity.Repr(got)}");
        Ensure((int)error.StatusCode == 405, $"the refusal carried HTTP status {(int)error.StatusCode}, expected 405");

        var byId = await Hold(s3, bucket, held);
        Ensure(byId == "ON", $"the held version under the marker reads {ReprHold(byId)}, expected Status ON");
        using (var read = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = held }))
        {
            var body = await S3Fidelity.ReadBody(read);
            Ensure(body.AsSpan().SequenceEqual("signed terms\n"u8), $"the held version under the marker serves {Py.Repr(body)}");
        }

        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = Key, VersionId = marker });
        var restored = await Hold(s3, bucket, null);
        Ensure(restored == "ON", $"with the marker removed the versionless read gave {ReprHold(restored)}");
    }

    private static async Task<string?> Hold(IAmazonS3 s3, string bucket, string? versionId) =>
        (await s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = bucket, Key = Key, VersionId = versionId })).LegalHold?.Status?.Value;

    /// <summary>The Python <c>repr</c> of a <c>LegalHold</c> member.</summary>
    private static string ReprHold(string? status) =>
        Py.Repr(status is null ? new Dictionary<string, object?>() : new Dictionary<string, object?> { ["Status"] = status });

    /// <summary><c>_drop_version</c>: deletes one version, releasing its legal hold first when it carries one.</summary>
    private static async Task DropVersion(IAmazonS3 s3, string bucket, string version, bool isHeld)
    {
        try
        {
            if (isHeld)
            {
                await s3.PutObjectLegalHoldAsync(new PutObjectLegalHoldRequest
                {
                    BucketName = bucket,
                    Key = Key,
                    VersionId = version,
                    LegalHold = new ObjectLockLegalHold { Status = ObjectLockLegalHoldStatus.Off },
                });
            }

            await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = Key, VersionId = version });
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode is "NoSuchBucket" or "NoSuchKey" or "NoSuchVersion")
        {
        }
    }
}
