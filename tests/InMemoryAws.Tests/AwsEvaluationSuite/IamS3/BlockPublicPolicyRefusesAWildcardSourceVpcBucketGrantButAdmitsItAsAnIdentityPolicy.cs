// Translated from behavioral/iam__s3/check_block_public_policy_refuses_a_wildcard_source_vpc_bucket_grant_but_admits_it_as_an_identity_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamS3;

/// <summary>iam__s3.block-public-policy-refuses-a-wildcard-source-vpc-bucket-grant-but-admits-it-as-an-identity-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class BlockPublicPolicyRefusesAWildcardSourceVpcBucketGrantButAdmitsItAsAnIdentityPolicy
{
    private const string Check = "block-public-policy-refuses-a-wildcard-source-vpc-bucket-grant-but-admits-it-as-an-identity-policy";

    // ===== helpers =====
    private static readonly List<IamTag> Tags =
    [
        new IamTag { Key = "sim2real:managed", Value = "true" },
        new IamTag { Key = "sim2real", Value = Check },
    ];

    /// <summary>
    /// A Principal "*" grant with a fixed aws:SourceVpc is accepted by BlockPublicPolicy; the same grant
    /// with a wildcard SourceVpc is public and refused, leaving the fixed grant in place. The identical
    /// wildcard grant is admitted unchanged as an identity policy, which the block exempts. Reference:
    /// https://docs.aws.amazon.com/AmazonS3/latest/userguide/access-control-block-public-access.html
    /// </summary>
    [Test]
    [DisplayName("iam__s3.block-public-policy-refuses-a-wildcard-source-vpc-bucket-grant-but-admits-it-as-an-identity-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var bucket = await MakeBucket(ctx, s3, "sim2real-bpp-");
        var callerArn = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;

        JsonNode? VpcGrant(string operatorValue, string vpc)
        {
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Sid"] = "VpcRead",
                    ["Effect"] = "Allow",
                    ["Principal"] = "*",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = $"arn:aws:s3:::{bucket}/*",
                    ["Condition"] = new JsonObject { [operatorValue] = new JsonObject { ["aws:SourceVpc"] = vpc } },
                }),
            };
        }

        var narrowGrant = VpcGrant("StringEquals", "vpc-1a2b3c4d");
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = Dumps(narrowGrant) });
        var storedNarrow = JsonNode.Parse((await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy);
        Ensure(
            Py.Equal(storedNarrow, narrowGrant),
            $"a grant scoped to one fixed aws:SourceVpc is not public and BlockPublicPolicy must accept it; got {Py.Repr(storedNarrow)}");

        JsonNode? condition = new JsonObject { ["StringLike"] = new JsonObject { ["aws:SourceVpc"] = "vpc-*" } };
        var resourceGrant = VpcGrant("StringLike", "vpc-*");
        var got = await Error(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = Dumps(resourceGrant) }));
        var want = ("AccessDenied", $"User: {callerArn} is not authorized to perform: s3:PutBucketPolicy on resource: \"arn:aws:s3:::{bucket}\" because public policies are prevented by the BlockPublicPolicy setting in S3 Block Public Access.");
        Ensure(
            got == want,
            $"a wildcard-valued aws:SourceVpc condition leaves the grant public and must be refused {Py.Repr(want)}; got {Py.Repr(got)}");
        var storedAfter = JsonNode.Parse((await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy);
        Ensure(
            Py.Equal(storedAfter, narrowGrant),
            $"the refused public grant must leave the earlier fixed-VPC policy unchanged; got {Py.Repr(storedAfter)}");

        var user = await MakeUser(ctx, iam, "sim2real-bpp-");
        JsonNode? identityGrant = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "VpcRead",
                ["Effect"] = "Allow",
                ["Action"] = "s3:GetObject",
                ["Resource"] = $"arn:aws:s3:::{bucket}/*",
                ["Condition"] = condition?.DeepClone(),
            }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = "vpc-read", PolicyDocument = Dumps(identityGrant) });
        JsonNode? stored = Document((await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = user, PolicyName = "vpc-read" })).PolicyDocument);
        Ensure(
            Py.Equal(stored, identityGrant),
            $"the identical wildcard-conditioned grant, carried as an identity policy, must be stored verbatim -- BlockPublicPolicy classifies only resource policies; got {Py.Repr(stored)}");
    }

    /// <summary>
    /// The (code, message) of the ClientError fn() raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it succeeded and returned {Py.Repr(result)}");

    /// <summary>
    /// A tagged bucket with every Block Public Access flag on; its teardown is registered at once.
    /// </summary>
    private static async Task<string> MakeBucket(FidelityContext ctx, AmazonS3Client s3, string prefix, bool versioned = false)
    {
        var bucket = FidelityContext.UniqueName(prefix);
        var kwargs = new PutBucketRequest { BucketName = bucket };
        // us-east-1 is named only because CreateBucket refuses a LocationConstraint there.
        if (ctx.Region != "us-east-1")
        {
            kwargs.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(kwargs);
        ctx.OnCleanup(() => EmptyAndDeleteBucket(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = S3Tags(Tags) });
        await s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest
        {
            BucketName = bucket,
            PublicAccessBlockConfiguration = new PublicAccessBlockConfiguration
            {
                BlockPublicAcls = true,
                IgnorePublicAcls = true,
                BlockPublicPolicy = true,
                RestrictPublicBuckets = true,
            },
        });

        if (versioned)
        {
            await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest
            {
                BucketName = bucket,
                VersioningConfig = new S3BucketVersioningConfig { Status = "Enabled" },
            });
        }

        return bucket;
    }

    /// <summary>
    /// Delete every object version and delete marker, then the bucket; raise unless already gone.
    /// </summary>
    private static async Task EmptyAndDeleteBucket(AmazonS3Client s3, string bucket)
    {
        await S3Fidelity.EmptyAndDelete(s3, bucket);
    }

    /// <summary>
    /// A tagged IAM user with no identity policy at creation; its teardown is registered at once.
    /// </summary>
    private static async Task<string> MakeUser(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Tags = Tags });
        ctx.OnCleanup(() => DeleteUser(iam, name));
        return name;
    }

    /// <summary>
    /// Teardown: drop the inline policy this check attaches, then the user.
    /// </summary>
    private static async Task DeleteUser(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
            foreach (var policy in ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = name })).PolicyNames ?? []))
            {
                await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = name, PolicyName = policy });
            }

            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = name });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }
}
