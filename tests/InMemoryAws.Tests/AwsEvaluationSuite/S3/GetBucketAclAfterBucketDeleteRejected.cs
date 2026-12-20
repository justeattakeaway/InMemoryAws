// Translated from behavioral/s3/check_get_bucket_acl_after_bucket_delete_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-bucket-acl-after-bucket-delete-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class GetBucketAclAfterBucketDeleteRejected
{
    private const string Check = "get-bucket-acl-after-bucket-delete-rejected";
    private static readonly (string?, string?) Gone = ("NoSuchBucket", "The specified bucket does not exist");

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex CanonicalId();

    /// <summary><c>_refused(fn)</c>: <c>(code, message)</c> the call is refused with; a success fails the check.</summary>
    private static async Task<(string?, string?)> Refused(Func<Task> call)
    {
        var error = await S3Fidelity.Error(call, "the call was expected to be refused but returned an answer");
        return (error.Code, error.Message ?? "");
    }

    /// <summary>Read the bucket's ACL until the delete is visible to it, then return the refusal.</summary>
    private static async Task<(string?, string?)> AclOnceGone(IAmazonS3 s3, string bucket, double budgetSeconds)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var error = await FidelityContext.CaptureError(() => s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket }));
            if (error is not null)
            {
                return (error.Code, error.Message ?? "");
            }

            if (clock.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"GetBucketAcl still answered for the deleted bucket after {budgetSeconds:F0}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static async Task RemoveBucket(IAmazonS3 s3, string bucket)
    {
        var error = await FidelityContext.CaptureError(() => s3.DeleteBucketAsync(bucket));
        if (error is not null && error.Code != "NoSuchBucket")
        {
            throw error.Exception;
        }
    }

    /// <summary>
    /// A live bucket with ACLs enabled reads and writes an ACL naming its owner with FULL_CONTROL;
    /// once the bucket is deleted, reading or writing its ACL is refused NoSuchBucket rather than
    /// answering a stale or default ACL.
    /// </summary>
    [Test]
    [DisplayName("s3.get-bucket-acl-after-bucket-delete-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-aclgone-");
        // Object Ownership BucketOwnerPreferred keeps ACLs enabled, so PutBucketAcl is accepted.
        await S3Fidelity.CreateNamedBucket(ctx, bucket, r => r.ObjectOwnership = ObjectOwnership.BucketOwnerPreferred);
        ctx.OnCleanup(() => RemoveBucket(s3, bucket));
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var ownerId = (await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = bucket, MaxBuckets = 1 })).Owner.Id;
        Ensure(
            CanonicalId().IsMatch(ownerId),
            $"the account's owner ID should be 64 lowercase hex characters, got {ownerId.Length} characters");

        async Task OwnerFullControl(string label)
        {
            var acl = await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket });
            var sameOwner = acl.Owner.Id == ownerId;
            Ensure(
                sameOwner,
                $"{label}: the ACL owner should equal the account's canonical user ID, matches={Py.Repr(sameOwner)}");
            var grants = (acl.Grants ?? []).Select(g => (g.Grantee.Type?.Value, g.Grantee.CanonicalUser == ownerId, g.Permission?.Value)).ToList();
            Ensure(
                grants.SequenceEqual([("CanonicalUser", true, "FULL_CONTROL")]),
                $"{label}: the ACL should be one owner FULL_CONTROL grant, got {Py.Repr(grants)}");
        }

        await OwnerFullControl("a new bucket");

        // Writing the canned private ACL to the live bucket is accepted and leaves the owner grant.
        var put = await s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = bucket, ACL = S3CannedACL.Private });
        var status = (int)put.HttpStatusCode;
        Ensure(status == 200, $"PutBucketAcl on the live bucket answered HTTP {status}, expected 200");
        await OwnerFullControl("after PutBucketAcl private");

        await s3.DeleteBucketAsync(bucket);
        await S3Fidelity.PollUntil(
            () => FidelityContext.CaptureError(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket })),
            error => error is { StatusCode: System.Net.HttpStatusCode.NotFound },
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(2),
            _ => "Waiter BucketNotExists failed: Max attempts exceeded");

        var got = await AclOnceGone(s3, bucket, 60.0);
        Ensure(got == Gone, $"GetBucketAcl on the deleted bucket answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Gone)}");
        got = await Refused(() => s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = bucket, ACL = S3CannedACL.Private }));
        Ensure(got == Gone, $"PutBucketAcl on the deleted bucket answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Gone)}");
    }
}
