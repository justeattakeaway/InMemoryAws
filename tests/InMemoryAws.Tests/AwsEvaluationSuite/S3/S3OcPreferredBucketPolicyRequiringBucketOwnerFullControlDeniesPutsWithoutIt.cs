// Translated from behavioral/s3/check_s3_oc_preferred_bucket_policy_requiring_bucket_owner_full_control_denies_puts_without_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-preferred-bucket-policy-requiring-bucket-owner-full-control-denies-puts-without-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcPreferredBucketPolicyRequiringBucketOwnerFullControlDeniesPutsWithoutIt
{
    /// <summary>
    /// On a BucketOwnerPreferred bucket, a policy denying PutObject unless s3:x-amz-acl is
    /// bucket-owner-full-control refuses a PUT without that ACL and admits it with. This is the
    /// documented way to make every uploader hand object ownership to the bucket owner.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-preferred-bucket-policy-requiring-bucket-owner-full-control-denies-puts-without-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(
            ctx,
            "sim2real-oc-bofc-",
            "s3-oc-preferred-bucket-policy-requiring-bucket-owner-full-control-denies-puts-without-it",
            ObjectOwnership.BucketOwnerPreferred);
        var rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(rules.SequenceEqual(["BucketOwnerPreferred"]), $"the bucket must carry the one BucketOwnerPreferred rule; got {Py.Repr(rules)}");

        // Positive control before the policy: a PUT without an ACL is accepted.
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "uploads/before-policy", ContentBody = "before" });

        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "RequireBucketOwnerFullControl",
                ["Effect"] = "Deny",
                ["Principal"] = "*",
                ["Action"] = "s3:PutObject",
                ["Resource"] = $"arn:aws:s3:::{bucket}/*",
                ["Condition"] = new JsonObject { ["StringNotEquals"] = new JsonObject { ["s3:x-amz-acl"] = "bucket-owner-full-control" } },
            }),
        };
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = policy.ToJsonString() });
        var callerArn = ctx.CallerArn;

        var (key, got) = await PollRefusal(k => s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = k, ContentBody = "no-acl" }));
        (string?, string?) want = (
            "AccessDenied",
            $"User: {callerArn} is not authorized to perform: s3:PutObject on resource: " +
            $"\"arn:aws:s3:::{bucket}/{key}\" with an explicit deny in a resource-based policy");
        Ensure(got == want, $"a PUT without the required ACL must be refused {Py.Repr(want)}; got {Py.Repr(got)}");

        var absent = await S3Fidelity.HeadError(s3, bucket, key);
        Ensure(absent == ("404", "Not Found"), $"the refused PUT must store nothing; HeadObject on its key answered {S3Fidelity.Repr(absent)}");

        // Restore: the identical PUT carrying bucket-owner-full-control is admitted.
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "no-acl", CannedACL = S3CannedACL.BucketOwnerFullControl });
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.SequenceEqual("no-acl"u8.ToArray()), $"the admitted PUT must be readable; got {Py.Repr(body)}");
        var acl = await S3Fidelity.ObjectAcl(s3, bucket, key);
        var grants = (acl.Grants ?? []).Select(g => (g.Grantee?.CanonicalUser, g.Permission?.Value)).ToList();
        Ensure(
            grants.SequenceEqual([(acl.Owner?.Id, "FULL_CONTROL")]),
            $"the admitted object must carry the bucket owner's FULL_CONTROL alone; got {grants.Count} grant(s) " +
            $"{Py.Repr(grants.Select(g => g.Value).ToList())}, owner matched: {Py.Repr(grants.Select(g => g.CanonicalUser == acl.Owner?.Id).ToList())}");
    }

    /// <summary>Bucket policies propagate eventually; the refusal is polled for within this deadline.</summary>
    private const double PolicyDeadlineSeconds = 120.0;

    /// <summary><c>_poll_refusal(put)</c>: PUT a fresh key until one is refused; returns (key, (code, message)).</summary>
    private static async Task<(string Key, (string? Code, string? Message) Error)> PollRefusal(Func<string, Task> put)
    {
        var clock = FidelityTime.StartNew();
        var n = 0;
        while (true)
        {
            var key = $"uploads/no-acl-{n}";
            if (await FidelityContext.CaptureError(() => put(key)) is { } error)
            {
                return (key, (error.Code, error.Message));
            }

            if (clock.Elapsed.TotalSeconds >= PolicyDeadlineSeconds)
            {
                throw Fail($"PUTs without the ACL kept succeeding for {PolicyDeadlineSeconds}s; the policy never took effect");
            }

            n++;
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
