// Translated from behavioral/s3/check_block_public_acls_rejects_an_all_users_grant_header_on_put_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.block-public-acls-rejects-an-all-users-grant-header-on-put-object</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class BlockPublicAclsRejectsAnAllUsersGrantHeaderOnPutObject
{
    private const string Check = "block-public-acls-rejects-an-all-users-grant-header-on-put-object";
    private const string AllUsers = "http://acs.amazonaws.com/groups/global/AllUsers";

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex CanonicalId();

    private static async Task<HashSet<(string? Who, string? Permission)>> Grants(IAmazonS3 s3, string bucket, string key) =>
        [.. (await S3Fidelity.ObjectGrants(s3, bucket, key)).Select(g => (g.Grantee?.CanonicalUser ?? g.Grantee?.URI, g.Permission?.Value))];

    private static string Repr(HashSet<(string? Who, string? Permission)> grants) =>
        grants.Count == 0 ? "set()" : "{" + string.Join(", ", grants.Select(g => $"({Py.Repr(g.Who)}, {Py.Repr(g.Permission)})")) + "}";

    /// <summary>
    /// BlockPublicAcls makes PutObject with an AllUsers x-amz-grant-read AccessDenied and stores
    /// nothing; an owner READ grant is stored, and with only IgnorePublicAcls on the AllUsers upload is
    /// stored while GetObjectAcl reports none of its ignored public grant.
    /// </summary>
    [Test]
    [DisplayName("s3.block-public-acls-rejects-an-all-users-grant-header-on-put-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-bpa-", ObjectOwnership.ObjectWriter);
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var config = S3Fidelity.PabDict(acls: true, ignoreAcls: false, policy: true, restrict: false);
        await s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest
        {
            BucketName = bucket,
            PublicAccessBlockConfiguration = S3Fidelity.Block(acls: true, ignoreAcls: false, policy: true, restrict: false),
        });
        var read = await S3Fidelity.PabDocument(s3, bucket);
        Ensure(S3Fidelity.SamePab(read, config), $"GetPublicAccessBlock read {Py.Repr(read)}, expected exactly {Py.Repr(config)}");

        var owner = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket })).Owner.Id;
        Ensure(CanonicalId().IsMatch(owner), "the bucket owner's canonical id is not 64 hex characters");
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "owner-read.txt",
            ContentBody = "granted to the owner",
            Grants = [S3Fidelity.UserGrant(owner, S3Permission.READ)],
        });
        var grants = await Grants(s3, bucket, "owner-read.txt");
        Ensure(grants.Contains((owner, "READ")), $"the owner READ grant header was not stored; grants are {Repr(grants)}");

        // The refusal names the calling principal, so it is read at run time rather than written down.
        var caller = ctx.CallerArn;
        var partition = caller.Split(':')[1];
        var denied = ("AccessDenied",
            $"User: {caller} is not authorized to perform: s3:PutObject on resource: " +
            $"\"arn:{partition}:s3:::{bucket}/all-users.txt\" because public ACLs are prevented by the " +
            "BlockPublicAcls setting in S3 Block Public Access.");
        Task PutAllUsers() => s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "all-users.txt",
            ContentBody = "granted to everyone",
            Grants = [S3Fidelity.GroupGrant(AllUsers, S3Permission.READ)],
        });
        var got = await S3Fidelity.ErrorPair(PutAllUsers, "the call was expected to be refused but returned a response");
        Ensure(
            got == denied,
            $"PutObject granting AllUsers READ under BlockPublicAcls gave code {Py.Repr(got.Code)}; message matches the BlockPublicAcls refusal: {Py.Repr(got.Message == denied.Item2)}");

        var missing = await S3Fidelity.HeadErrorPair(() => s3.GetObjectMetadataAsync(bucket, "all-users.txt"), "the call was expected to be refused but returned a response");
        Ensure(missing.Code == "404", $"HeadObject on the refused key gave {S3Fidelity.Repr(missing)}, expected a 404");
        var keys = await S3Fidelity.SortedKeys(s3, bucket);
        Ensure(keys.SequenceEqual(["owner-read.txt"]), $"the bucket lists {Py.Repr(keys)}; only the owner-granted object may exist");

        // Lifting only the block keeps the stored public grant ignored, so the object stays private.
        var lifted = S3Fidelity.PabDict(acls: false, ignoreAcls: true, policy: true, restrict: false);
        await s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest
        {
            BucketName = bucket,
            PublicAccessBlockConfiguration = S3Fidelity.Block(acls: false, ignoreAcls: true, policy: true, restrict: false),
        });
        read = await S3Fidelity.PabDocument(s3, bucket);
        Ensure(S3Fidelity.SamePab(read, lifted), $"GetPublicAccessBlock read {Py.Repr(read)}, expected exactly {Py.Repr(lifted)}");
        await PutAllUsers();
        var stored = await Grants(s3, bucket, "all-users.txt");
        Ensure(stored.Count == 0, $"under IgnorePublicAcls the AllUsers-only object reads grants {Repr(stored)}, expected none reported");
        var body = await S3Fidelity.GetBytes(s3, bucket, "all-users.txt");
        Ensure(body.SequenceEqual("granted to everyone"u8.ToArray()), "the AllUsers upload did not read back");
    }
}
