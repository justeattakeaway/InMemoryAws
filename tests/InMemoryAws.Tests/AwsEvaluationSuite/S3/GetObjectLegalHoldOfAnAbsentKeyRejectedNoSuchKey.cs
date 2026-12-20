// Translated from behavioral/s3/check_get_object_legal_hold_of_an_absent_key_rejected_no_such_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-object-legal-hold-of-an-absent-key-rejected-no-such-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetObjectLegalHoldOfAnAbsentKeyRejectedNoSuchKey
{
    private const string Check = "get-object-legal-hold-of-an-absent-key-rejected-no-such-key";
    private const string Held = "evidence/held.bin";
    private const string Later = "evidence/arrives-later.bin";

    /// <summary>Lift the version's legal hold, then delete the version; a gone bucket or version is done.</summary>
    private static async Task ReleaseAndDelete(IAmazonS3 s3, string bucket, string key, string version)
    {
        var error = await FidelityContext.CaptureError(async () =>
        {
            await s3.PutObjectLegalHoldAsync(new PutObjectLegalHoldRequest
            {
                BucketName = bucket,
                Key = key,
                VersionId = version,
                LegalHold = new ObjectLockLegalHold { Status = ObjectLockLegalHoldStatus.Off },
            });
            await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, VersionId = version });
        });
        if (error is not null && error.Code is not ("NoSuchBucket" or "NoSuchKey" or "NoSuchVersion"))
        {
            throw error.Exception;
        }
    }

    private static async Task DeleteBucket(IAmazonS3 s3, string bucket)
    {
        var error = await FidelityContext.CaptureError(() => s3.DeleteBucketAsync(bucket));
        if (error is not null && error.Code != "NoSuchBucket")
        {
            throw error.Exception;
        }
    }

    private static async Task<string?> LegalHold(IAmazonS3 s3, string bucket, string key) =>
        (await s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = bucket, Key = key })).LegalHold?.Status?.Value;

    /// <summary>
    /// GetObjectLegalHold of a key absent from an Object Lock bucket is refused NoSuchKey, while a
    /// held object beside it reads ON; once the key is written its legal hold reads normally.
    /// </summary>
    [Test]
    [DisplayName("s3.get-object-legal-hold-of-an-absent-key-rejected-no-such-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-lhk-");
        await S3Fidelity.CreateNamedBucket(ctx, bucket, r => r.ObjectLockEnabledForBucket = true);
        ctx.OnCleanup(() => DeleteBucket(s3, bucket));
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var held = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Held,
            ContentBody = "exhibit A\n",
            ObjectLockLegalHoldStatus = ObjectLockLegalHoldStatus.On,
        });
        ctx.OnCleanup(() => ReleaseAndDelete(s3, bucket, Held, held.VersionId));
        var control = await LegalHold(s3, bucket, Held);
        Ensure(control == "ON", $"the held object's legal hold reads {Py.Repr(new Dictionary<string, object?> { ["Status"] = control })}, expected Status ON");

        var got = await S3Fidelity.RefusalWithStatus(
            () => s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = bucket, Key = Later }),
            "the call should have been refused but returned an answer");
        Ensure(
            got == ("NoSuchKey", "The specified key does not exist.", 404),
            $"GetObjectLegalHold of an absent key answered {S3Fidelity.Repr(got)}");
        var listed = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = Later });
        var versions = (listed.Versions ?? []).Where(v => !v.IsDeleteMarker.GetValueOrDefault()).Select(v => v.Key).ToList();
        Ensure(versions.Count == 0, $"the refused read left versions under the absent key: {Py.Repr(versions)}");
        var after = await LegalHold(s3, bucket, Held);
        Ensure(after == "ON", $"the held object's legal hold changed to {Py.Repr(new Dictionary<string, object?> { ["Status"] = after })} after the refusal");

        var later = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Later,
            ContentBody = "exhibit B\n",
            ObjectLockLegalHoldStatus = ObjectLockLegalHoldStatus.Off,
        });
        ctx.OnCleanup(() => ReleaseAndDelete(s3, bucket, Later, later.VersionId));
        var now = await LegalHold(s3, bucket, Later);
        Ensure(now == "OFF", $"the newly written key's legal hold reads {Py.Repr(new Dictionary<string, object?> { ["Status"] = now })}, expected Status OFF");
    }
}
