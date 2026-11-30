// Translated from behavioral/s3/check_bucket_created_without_access_settings_is_private_to_its_owner.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-created-without-access-settings-is-private-to-its-owner</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketCreatedWithoutAccessSettingsIsPrivateToItsOwner
{
    private const string Check = "bucket-created-without-access-settings-is-private-to-its-owner";

    /// <summary>
    /// A bucket created with no access settings is private: only its owner is granted, every
    /// Block Public Access flag is on, there is no policy, ACLs are disabled, and its objects
    /// inherit an owner-only ACL while a public-read upload is refused and writes nothing.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/access-control-block-public-access.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/about-object-ownership.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-created-without-access-settings-is-private-to-its-owner")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-privdef-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket)); // us-east-1 is the one Region whose CreateBucket takes no LocationConstraint.
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });

        // The caller's canonical id comes from ListBuckets, independent of the ACL it is compared to.
        var mine = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = bucket, MaxBuckets = 1 });
        Ensure((mine.Buckets ?? []).Select(b => b.BucketName).SequenceEqual([bucket]), "ListBuckets does not list the new bucket");
        var owner = mine.Owner.Id;
        Ensure(Regex.IsMatch(owner, "^[0-9a-f]{64}$"), $"ListBuckets reports an owner id of {owner.Length} characters; expected 64 lowercase hex");

        var acl = await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket });
        Ensure(acl.Owner.Id == owner, "the new bucket's ACL names an owner other than the caller");
        var grants = Grants(acl.Grants);
        Ensure(OwnerOnly(grants, owner),
            $"a new bucket's ACL holds {grants.Count} grant(s) {Py.Repr(grants.Select(g => (object?)$"({Py.Repr(g.Type)}, {Py.Repr(g.Permission)}, {(g.Id == owner ? "True" : "False")})").ToList())} as (type, permission, is-owner); "
            + "expected a single FULL_CONTROL grant to the owner");

        var pab = (await s3.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = bucket })).PublicAccessBlockConfiguration;
        Ensure(pab.BlockPublicAcls == true && pab.IgnorePublicAcls == true && pab.BlockPublicPolicy == true && pab.RestrictPublicBuckets == true,
            $"a new bucket's Block Public Access settings are {{'BlockPublicAcls': {Py.Repr(pab.BlockPublicAcls)}, 'IgnorePublicAcls': {Py.Repr(pab.IgnorePublicAcls)}, "
            + $"'BlockPublicPolicy': {Py.Repr(pab.BlockPublicPolicy)}, 'RestrictPublicBuckets': {Py.Repr(pab.RestrictPublicBuckets)}}}; expected all four enabled");

        var rules = (await s3.GetBucketOwnershipControlsAsync(new GetBucketOwnershipControlsRequest { BucketName = bucket })).OwnershipControls.Rules ?? [];
        var ownership = rules.Select(r => r.ObjectOwnership?.Value).ToList();
        Ensure(ownership.SequenceEqual(["BucketOwnerEnforced"]), $"a new bucket's ownership controls are {Py.Repr(ownership)}; expected BucketOwnerEnforced");

        // The .NET SDK answers NoSuchBucketPolicy as an empty success: read the refusal off the wire.
        var policyError = await S3Fidelity.RawError(ctx, "GET", $"{bucket}?policy", "the request was accepted, expected a refusal");
        var got = (policyError.Code, policyError.Message);
        Ensure(got == ("NoSuchBucketPolicy", "The bucket policy does not exist"), $"GetBucketPolicy on a new bucket answered {S3Fidelity.Repr(got)}; expected NoSuchBucketPolicy");

        const string key = "private/report.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream("owner eyes only"u8.ToArray()) });
        var objAcl = await s3.GetObjectAclAsync(new GetObjectAclRequest { BucketName = bucket, Key = key });
        Ensure(objAcl.Owner.Id == owner, "the object is owned by someone other than the bucket owner");
        var objGrants = Grants(objAcl.Grants);
        Ensure(OwnerOnly(objGrants, owner), $"an object uploaded with no ACL carries {objGrants.Count} grant(s); expected a single FULL_CONTROL grant to the bucket owner");

        const string publicKey = "private/shared.txt";
        got = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = publicKey, InputStream = new MemoryStream("for everyone"u8.ToArray()), CannedACL = S3CannedACL.PublicRead }),
            "the request was accepted, expected a refusal");
        Ensure(got == ("AccessControlListNotSupported", "The bucket does not allow ACLs"),
            $"a public-read upload to a new bucket answered {S3Fidelity.Repr(got)}; expected AccessControlListNotSupported");

        var listed = (await S3CoreFidelity.ListAllKeys(s3, bucket)).Order(StringComparer.Ordinal).ToList();
        Ensure(listed.SequenceEqual([key]), $"the bucket lists {Py.Repr(listed)}; the refused upload must write nothing");
        var after = Grants((await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket })).Grants);
        Ensure(OwnerOnly(after, owner), $"the bucket ACL changed to {after.Count} grant(s) after the object writes");
    }

    /// <summary><c>_grants(acl)</c>: each grant as (grantee type, grantee id or URI, permission), sorted.</summary>
    private static List<(string? Type, string? Id, string? Permission)> Grants(IEnumerable<S3Grant>? grants) =>
        [.. (grants ?? [])
            .Select(g => (g.Grantee?.Type?.Value, g.Grantee?.CanonicalUser ?? g.Grantee?.URI, g.Permission?.Value))
            .OrderBy(g => g.Item1, StringComparer.Ordinal).ThenBy(g => g.Item2, StringComparer.Ordinal).ThenBy(g => g.Item3, StringComparer.Ordinal)];

    private static bool OwnerOnly(List<(string? Type, string? Id, string? Permission)> grants, string owner) =>
        grants.SequenceEqual([("CanonicalUser", owner, "FULL_CONTROL")]);
}
