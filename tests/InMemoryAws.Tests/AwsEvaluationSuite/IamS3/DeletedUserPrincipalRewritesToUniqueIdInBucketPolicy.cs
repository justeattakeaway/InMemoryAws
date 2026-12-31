// Translated from behavioral/iam__s3/check_deleted_user_principal_rewrites_to_unique_id_in_bucket_policy.py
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

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamS3;

/// <summary>iam__s3.deleted-user-principal-rewrites-to-unique-id-in-bucket-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeletedUserPrincipalRewritesToUniqueIdInBucketPolicy
{
    private const string Check = "iam__s3.deleted-user-principal-rewrites-to-unique-id-in-bucket-policy";

    /// <summary>
    /// After the named user is deleted, GetBucketPolicy reports that principal as the user's AIDA unique id
    /// instead of its ARN, since S3 stores principals by unique id; the Deny is unchanged. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_identifiers.html#identifiers-unique-ids
    /// </summary>
    [Test]
    [DisplayName("iam__s3.deleted-user-principal-rewrites-to-unique-id-in-bucket-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var est = await S3ProfileEstate.Build(ctx, Check);
        var bucket = est.Bucket;
        var uid = (await iam.GetUserAsync(new GetUserRequest { UserName = est.Dev })).User.UserId;
        Ensure(uid.StartsWith("AIDA", StringComparison.Ordinal), $"an IAM user's unique id starts AIDA; GetUser returned {Py.Repr(uid)}");

        JsonNode? named = JsonNode.Parse(
            (await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy)!["Statement"]![1]!["Principal"];
        Ensure(Py.Equal(named, new JsonObject { ["AWS"] = est.DevArn }), $"before the delete the grant names {Py.Repr(named)}");

        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = est.Dev });
        var got = await Poll(
            async () => JsonNode.Parse((await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy),
            d => !Py.Equal(d!["Statement"]![1]!["Principal"], new JsonObject { ["AWS"] = est.DevArn }),
            timeoutS: 300,
            intervalS: 10,
            description: "the deleted user's ARN stops appearing in the stored bucket policy");
        Ensure(
            Py.Equal(got!["Statement"]![1]!["Principal"], new JsonObject { ["AWS"] = uid }),
            $"a deleted principal is reported by its unique id {Py.Repr(uid)}; got {Py.Repr(got!["Statement"]![1]!["Principal"])}");
        Ensure(
            Py.Equal(got!["Statement"]![0], est.Policy["Statement"]![0]),
            $"the Deny statement must be untouched by the principal rewrite; got {Py.Repr(got!["Statement"]![0])}");
    }
}
