// Translated from behavioral/iam__s3/check_dev_profile_get_object_reports_the_owners_sse_s3_and_version_metadata.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ProfileEstate;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamS3;

/// <summary>iam__s3.dev-profile-get-object-reports-the-owners-sse-s3-and-version-metadata</summary>
[Category("AwsEvaluationSuite")]
public sealed class DevProfileGetObjectReportsTheOwnersSseS3AndVersionMetadata
{
    private const string Check = "iam__s3.dev-profile-get-object-reports-the-owners-sse-s3-and-version-metadata";

    /// <summary>
    /// Signed as the DEV user -- granted only through the bucket policy, with no identity policy of its own
    /// -- GetObject on the seeded object reports the same ServerSideEncryption and VersionId as the owner's
    /// HeadObject: the metadata belongs to the object, not the reader's privilege.
    /// </summary>
    [Test]
    [DisplayName("iam__s3.dev-profile-get-object-reports-the-owners-sse-s3-and-version-metadata")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var est = await S3ProfileEstate.Build(ctx, Check);
        var bucket = est.Bucket;

        var ownerHead = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = SeedKey });
        Ensure(
            ownerHead.ServerSideEncryptionMethod == "AES256",
            $"the owner's HeadObject must show the bucket default SSE-S3; got {Py.Repr(ownerHead.ServerSideEncryptionMethod)}");
        Ensure(
            ownerHead.VersionId == est.Version && est.Version is not (null or "null"),
            $"a versioned bucket mints a real version id; PutObject said {Py.Repr(est.Version)}, HeadObject says {Py.Repr(ownerHead.VersionId)}");

        var attached = ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = est.Dev })).AttachedPolicies ?? []);
        var inline = ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = est.Dev })).PolicyNames ?? []);
        var groups = ((await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = est.Dev })).Groups ?? []);
        Ensure(
            Py.Equal((attached, inline, groups), (new List<AttachedPolicyType>(), new List<string>(), new List<Group>())),
            $"the DEV user must hold no identity grant of its own, so the read below can only come from the bucket policy; attached={Py.Repr(attached)} inline={Py.Repr(inline)} groups={Py.Repr(groups)}");

        var asDev = await est.SignInAs(est.Dev);
        var (_, devGet, _) = await Poll(
            () => Signed(() => asDev.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = SeedKey })),
            r => r.Result is not null,
            timeoutS: 240,
            intervalS: 4,
            description: "the bucket policy alone authorizes the DEV user's GetObject");
        await S3Fidelity.ReadBody(devGet!);
        Ensure(
            Py.Equal(devGet!.ServerSideEncryptionMethod, ownerHead.ServerSideEncryptionMethod),
            $"the DEV user's GetObject reports ServerSideEncryption={Py.Repr(devGet.ServerSideEncryptionMethod)}, the owner's HeadObject reports {Py.Repr(ownerHead.ServerSideEncryptionMethod)}");
        Ensure(
            devGet.VersionId == ownerHead.VersionId,
            $"the DEV user's GetObject reports VersionId={Py.Repr(devGet.VersionId)}, the owner's HeadObject reports {Py.Repr(ownerHead.VersionId)}");
    }
}
