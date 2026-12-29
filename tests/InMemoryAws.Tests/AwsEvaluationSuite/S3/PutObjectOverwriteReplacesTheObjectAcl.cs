// Translated from behavioral/s3/check_put_object_overwrite_replaces_the_object_acl.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-overwrite-replaces-the-object-acl</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectOverwriteReplacesTheObjectAcl
{
    private const string Check = "put-object-overwrite-replaces-the-object-acl";

    /// <summary>
    /// Overwriting an object with PutObject replaces its ACL with the one the new write carries:
    /// an explicit grant is dropped by a plain overwrite, and a later grant does not merge the old one.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/acl-overview.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-overwrite-replaces-the-object-acl")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-behav-oacl-", Check, ObjectOwnership.ObjectWriter);
        var owner = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket })).Owner.Id;
        Ensure(owner.Length == 64, $"the bucket owner's canonical id has {owner.Length} characters, expected 64");
        const string key = "acl/overwritten.txt";
        HashSet<(string? Id, string? Permission)> readOnly = [(owner, "READ")];
        HashSet<(string? Id, string? Permission)> ownerFull = [(owner, "FULL_CONTROL")];

        await s3.PutObjectAsync(Write(bucket, key, "first write", owner));
        var granted = await Grants(s3, bucket, key);
        Ensure(granted.SetEquals(readOnly), $"the first write's ACL is {Sorted(granted)}, expected READ only");

        await s3.PutObjectAsync(Write(bucket, key, "second write"));
        var plain = await Grants(s3, bucket, key);
        Ensure(plain.SetEquals(ownerFull), $"after a plain overwrite the ACL is {Sorted(plain)}, expected the default owner grant only");
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.AsSpan().SequenceEqual("second write"u8), $"the overwritten object reads {Py.Repr(body)}");

        await s3.PutObjectAsync(Write(bucket, key, "third write", owner));
        var regranted = await Grants(s3, bucket, key);
        Ensure(
            regranted.SetEquals(readOnly),
            $"after a granting overwrite the ACL is {Sorted(regranted)}; the earlier FULL_CONTROL must not remain");

        // A neighbour key never overwritten keeps the default grant throughout.
        await s3.PutObjectAsync(Write(bucket, "acl/untouched.txt", "x"));
        var untouched = await Grants(s3, bucket, "acl/untouched.txt");
        Ensure(untouched.SetEquals(ownerFull), $"an object written once without ACL headers has {Sorted(untouched)}");
    }

    /// <summary>A PutObject of <paramref name="body"/>, with <c>GrantRead=f'id="{owner}"'</c> when an owner is given.</summary>
    private static PutObjectRequest Write(string bucket, string key, string body, string? grantReadTo = null)
    {
        var request = new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = body };
        if (grantReadTo is not null)
        {
            request.Grants = [S3Fidelity.UserGrant(grantReadTo, S3Permission.READ)];
        }

        return request;
    }

    private static async Task<HashSet<(string? Id, string? Permission)>> Grants(AmazonS3Client s3, string bucket, string key) =>
        S3Fidelity.GrantPairs((await S3Fidelity.ObjectAcl(s3, bucket, key)).Grants);

    private static string Sorted(HashSet<(string? Id, string? Permission)> grants) => Py.Repr(grants.Order().ToList());
}
