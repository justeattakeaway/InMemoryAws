// Translated from behavioral/s3/check_object_legal_hold_read_in_a_missing_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-legal-hold-read-in-a-missing-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectLegalHoldReadInAMissingBucketRejected
{
    private static readonly (string? Code, string? Message) NoBucket = ("NoSuchBucket", "The specified bucket does not exist");
    private static readonly (string? Code, string? Message) NoKey = ("NoSuchKey", "The specified key does not exist.");

    /// <summary>
    /// GetObjectLegalHold naming a bucket that does not exist is refused NoSuchBucket, even for a
    /// key and version that hold a legal hold in a real lock-enabled bucket, and no bucket appears.
    /// </summary>
    [Test]
    [DisplayName("s3.object-legal-hold-read-in-a-missing-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var heldBucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lhmb-", objectLockEnabled: true);
        var absentBucket = FidelityContext.UniqueName("sim2real-lhmb-none-");
        const string key = "records/ledger-2024.csv";
        var put = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = heldBucket,
            Key = key,
            InputStream = new MemoryStream("account,amount\nA-17,42\n"u8.ToArray()),
            ObjectLockLegalHoldStatus = ObjectLockLegalHoldStatus.On,
        });
        var version = put.VersionId;

        // _empty_and_delete releases every hold before the versions go.
        ctx.OnCleanup(() => s3.PutObjectLegalHoldAsync(new PutObjectLegalHoldRequest
        {
            BucketName = heldBucket,
            Key = key,
            VersionId = version,
            LegalHold = new ObjectLockLegalHold { Status = ObjectLockLegalHoldStatus.Off },
        }));
        var held = await Hold(s3, heldBucket, key, version);
        Ensure(held == "ON", $"the held version's legal hold read back as {ReprHold(held)}");

        var got = await Refused(() => Hold(s3, absentBucket, key, version));
        Ensure(got == NoBucket, $"a versioned legal-hold read in a missing bucket answered {S3Fidelity.Repr(got)}");
        got = await Refused(() => Hold(s3, absentBucket, key, null));
        Ensure(got == NoBucket, $"a legal-hold read of the latest version answered {S3Fidelity.Repr(got)}");
        var head = await S3Fidelity.HeadErrorPair(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = absentBucket }));
        Ensure(head.Code == "404", $"HeadBucket on the missing bucket answered {S3Fidelity.Repr(head)}, expected 404");
        got = await Refused(() => Hold(s3, heldBucket, "records/absent.csv", null));
        Ensure(got == NoKey, $"a legal-hold read of an absent key in the real bucket answered {S3Fidelity.Repr(got)}");
        var again = await Hold(s3, heldBucket, key, version);
        Ensure(again == "ON", $"after the refusals the held version's legal hold read {ReprHold(again)}");
    }

    private static async Task<string?> Hold(IAmazonS3 s3, string bucket, string key, string? versionId) =>
        (await s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = bucket, Key = key, VersionId = versionId })).LegalHold?.Status?.Value;

    private static string ReprHold(string? status) =>
        Py.Repr(status is null ? null : new Dictionary<string, object?> { ["Status"] = status });

    private static Task<(string? Code, string? Message)> Refused(Func<Task> call) =>
        S3Fidelity.ErrorPair(call, "the call was expected to be refused, yet it returned");
}
