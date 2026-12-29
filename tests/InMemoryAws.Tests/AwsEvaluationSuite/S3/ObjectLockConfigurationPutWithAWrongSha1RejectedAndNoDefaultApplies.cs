// Translated from behavioral/s3/check_object_lock_configuration_put_with_a_wrong_sha1_rejected_and_no_default_applies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.Runtime.Internal;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-lock-configuration-put-with-a-wrong-sha1-rejected-and-no-default-applies</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectLockConfigurationPutWithAWrongSha1RejectedAndNoDefaultApplies
{
    private const string Check = "object-lock-configuration-put-with-a-wrong-sha1-rejected-and-no-default-applies";
    private const string Sha1Header = "x-amz-checksum-sha1";
    private const string Accepted = "the request was accepted, expected a refusal";
    private static readonly Dictionary<string, object?> Rule = S3LockConfiguration.Dict("GOVERNANCE", days: 1);

    /// <summary><c>_sha1_of_truncated_body</c>: puts the SHA-1 of the body minus its last byte in the header, so it covers other bytes.</summary>
    private static void Sha1OfTruncatedBody(IRequest request)
    {
        Ensure(S3Fidelity.RequestHeader(request, Sha1Header) is not null, $"PutObjectLockConfiguration had no {Sha1Header} header");
        S3Fidelity.SetRequestHeader(request, Sha1Header, S3Fidelity.Sha1B64(S3Fidelity.RequestBody(request)[..^1]));
    }

    /// <summary>
    /// A PutObjectLockConfiguration whose SHA-1 does not cover its body is refused with BadDigest
    /// and sets no default retention on new objects; the true SHA-1 sets one that new objects inherit.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutObjectLockConfiguration.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-lock-configure.html
    /// </summary>
    [Test]
    [DisplayName("s3.object-lock-configuration-put-with-a-wrong-sha1-rejected-and-no-default-applies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var hook = new S3OperationHook<PutObjectLockConfigurationRequest>(ctx);
        var s3 = hook.Client;
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-olcsha1-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        Task<PutObjectLockConfigurationResponse> PutRule() => s3.PutObjectLockConfigurationAsync(new PutObjectLockConfigurationRequest
        {
            BucketName = bucket,
            ObjectLockConfiguration = new ObjectLockConfiguration
            {
                ObjectLockEnabled = ObjectLockEnabled.Enabled,
                Rule = new ObjectLockRule { DefaultRetention = new DefaultRetention { Mode = ObjectLockRetentionMode.Governance, Days = 1 } },
            },
            ChecksumAlgorithm = ChecksumAlgorithm.SHA1,
        });

        var got = await S3Fidelity.RefusalWithStatus(() => hook.During(Sha1OfTruncatedBody, PutRule), Accepted);
        var want = ("BadDigest", "The SHA1 you specified did not match the calculated checksum.", 400);
        Ensure(got == want, $"a lock configuration with a wrong SHA-1 answered {Py.Repr(got)}, want {Py.Repr(want)}");

        var before = await S3LockConfiguration.Read(ctx, bucket);
        Ensure(Py.Equal(before, S3LockConfiguration.Dict()), $"after the refusal the bucket's lock configuration reads {Py.Repr(before)}, want no Rule");
        var plain = await S3BucketCompare.Put(s3, bucket, "drafts/before.txt", "written before the rule"u8.ToArray());
        var head = await S3Fidelity.HeadObject(s3, bucket, "drafts/before.txt", r => r.VersionId = plain.VersionId);
        Ensure(head.ObjectLockMode is null, $"an object written after the refused rule carries ObjectLockMode {Py.Repr(head.ObjectLockMode?.Value)}");

        await PutRule();

        // Bucket configuration may reach every reader late: poll the read-back and the inherited mode.
        var budget = Math.Min(120.0, Math.Max(10.0, ctx.TimeLeftSeconds - 90.0));
        var clock = FidelityTime.StartNew();
        Dictionary<string, object?> after;
        while (true)
        {
            after = await S3LockConfiguration.Read(ctx, bucket);
            if (Py.Equal(after, Rule) || clock.Elapsed.TotalSeconds > budget)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(Py.Equal(after, Rule), $"the accepted lock configuration reads back {Py.Repr(after)}, sent {Py.Repr(Rule)}");

        DateTime writtenAt;
        PutObjectResponse ruled;
        GetObjectMetadataResponse inherited;
        var attempts = 0;
        while (true)
        {
            writtenAt = FidelityTime.UtcNow.UtcDateTime;
            ruled = await S3BucketCompare.Put(s3, bucket, "drafts/after.txt", "written under the rule"u8.ToArray());
            inherited = await S3Fidelity.HeadObject(s3, bucket, "drafts/after.txt", r => r.VersionId = ruled.VersionId);
            if (inherited.ObjectLockMode?.Value == "GOVERNANCE" || clock.Elapsed.TotalSeconds > budget || ++attempts == 10)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(
            inherited.ObjectLockMode?.Value == "GOVERNANCE",
            $"an object written under the rule carries ObjectLockMode {Py.Repr(inherited.ObjectLockMode?.Value)}");
        Ensure(inherited.ObjectLockRetainUntilDate is not null, "the inheriting object reports no retain-until");
        var retain = S3Fidelity.Utc(inherited.ObjectLockRetainUntilDate);

        // Days=1 puts the retain-until date one day after the write; allow an hour either side.
        var span = retain - writtenAt;
        Ensure(
            TimeSpan.FromHours(23) <= span && span <= TimeSpan.FromHours(25),
            $"the inherited retain-until date {retain:O} is {span} after the write, want about 1 day");
        var refused = await S3Fidelity.RefusalWithStatus(() => s3.DeleteObjectAsync(bucket, "drafts/after.txt", ruled.VersionId), Accepted);
        var locked = ("AccessDenied", "Access Denied because object protected by object lock.", 403);
        Ensure(refused == locked, $"deleting the defaulted version answered {Py.Repr(refused)}, want {Py.Repr(locked)}");
        await s3.DeleteObjectAsync(bucket, "drafts/before.txt", plain.VersionId);
        var gone = await S3Fidelity.RefusalWithStatus(() => S3Fidelity.HeadObject(s3, bucket, "drafts/before.txt", r => r.VersionId = plain.VersionId), Accepted);
        Ensure(gone.Status == 404, $"the unretained version still answers HeadObject with {Py.Repr(gone)}");
    }
}
