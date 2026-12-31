// Translated from behavioral/iam__s3/check_bucket_policy_group_principal_rejected_while_group_policy_grants_member.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamS3;

/// <summary>iam__s3.bucket-policy-group-principal-rejected-while-group-policy-grants-member</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicyGroupPrincipalRejectedWhileGroupPolicyGrantsMember
{
    private const string Check = "bucket-policy-group-principal-rejected-while-group-policy-grants-member";

    private const string Key = "test-data.json";
    private static readonly byte[] Body = "{\"message\": \"Profile access test file\", \"testData\": {\"id\": 1, \"status\": \"active\"}}"u8.ToArray();

    private static readonly List<IamTag> Tags =
    [
        new IamTag { Key = "sim2real:managed", Value = "true" },
        new IamTag { Key = "sim2real", Value = Check },
    ];

    /// <summary>
    /// An IAM group is not a principal: a bucket policy naming a group ARN is refused MalformedPolicy,
    /// unlike its member's ARN. Access for the group's members has to come from the group's own policy,
    /// which does authorize the member's GetObject.
    /// </summary>
    [Test]
    [DisplayName("iam__s3.bucket-policy-group-principal-rejected-while-group-policy-grants-member")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var bucket = await MakeBucket(ctx, s3, "sim2real-bap-");
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            InputStream = new MemoryStream(Body),
            ContentType = "application/json",
        });
        var (stg, stgArn) = await MintUser(ctx, iam, "sim2real-bap-stg-");

        var group = FidelityContext.UniqueName("sim2real-bap-readers-");
        var groupArn = (await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group })).Group.Arn;
        ctx.OnCleanup(() => DropGroup(iam, group));
        await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest
        {
            GroupName = group,
            PolicyName = "read-bucket",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = $"arn:aws:s3:::{bucket}/*",
                }),
            }),
        });
        await iam.AddUserToGroupAsync(new AddUserToGroupRequest { GroupName = group, UserName = stg });

        JsonNode? Grant(string principal)
        {
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Sid"] = "ReadersRead",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = principal },
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = $"arn:aws:s3:::{bucket}/*",
                }),
            };
        }

        // Positive control: the identical statement naming the member user is accepted.
        await PutBucketPolicy(s3, bucket, Grant(stgArn));
        var before = (await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy;

        var got = await Error(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = Dumps(Grant(groupArn)) }));
        Ensure(
            got == ("MalformedPolicy", "Invalid principal in policy"),
            $"a group ARN as a bucket-policy principal must be refused ('MalformedPolicy', 'Invalid principal in policy'); got {Py.Repr(got)}");
        var after = (await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy;
        Ensure(after == before, "the refused write changed the stored bucket policy");

        // With no bucket policy at all, the group's identity policy alone authorizes its member.
        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        var gone = await S3Fidelity.RawError(ctx, "GET", $"/{bucket}?policy");
        Ensure(
            (gone.Code, gone.Message) == ("NoSuchBucketPolicy", "The bucket policy does not exist"),
            $"the bucket policy must be gone before the member reads; got {Py.Repr(gone)}");
        var key = await MintKey(ctx, iam, stg);
        var asStg = ctx.S3Client(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));
        var read = await Poll(
            () => Signed(() => S3Fidelity.GetBytes(asStg, bucket, Key)),
            r => r.Code == "OK",
            timeoutS: 240,
            intervalS: 5,
            description: "the group's inline policy authorizes the member's GetObject");
        Ensure(Py.Equal(read, ("OK", Body)), $"the member must read the object's exact bytes; got {Py.Repr(read)}");
    }

    /// <summary>
    /// Remove members and inline policies, then the group; raise unless already gone.
    /// </summary>
    private static async Task DropGroup(AmazonIdentityManagementServiceClient iam, string group)
    {
        try
        {
            foreach (var u in ((await iam.GetGroupAsync(new GetGroupRequest { GroupName = group })).Users ?? []))
            {
                await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = group, UserName = u.UserName });
            }

            foreach (var p in ((await iam.ListGroupPoliciesAsync(new ListGroupPoliciesRequest { GroupName = group })).PolicyNames ?? []))
            {
                await iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = group, PolicyName = p });
            }

            await iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// The (code, message) of the ClientError fn() raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it succeeded and returned {Py.Repr(result)}");

    /// <summary>
    /// Bounded poll on an observable condition; raises on timeout.
    /// </summary>
    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, string description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        T last = default!;

        while (FidelityTime.Monotonic() < deadline)
        {
            last = await probe();

            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"{description} not met within {timeoutS}s; last {Py.Repr(last)}");
    }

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
    /// Create one tagged IAM user with no policy and register its teardown. Returns (name, arn).
    /// </summary>
    private static async Task<(string, string)> MintUser(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        var arn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Tags = Tags })).User.Arn;
        ctx.OnCleanup(() => DropUser(iam, name));
        return (name, arn);
    }

    /// <summary>
    /// Remove what makes DeleteUser raise DeleteConflict, then the user; raise unless already gone.
    /// </summary>
    private static async Task DropUser(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
            foreach (var k in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = name })).AccessKeyMetadata ?? []))
            {
                await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = name, AccessKeyId = k.AccessKeyId });
            }

            foreach (var p in ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = name })).PolicyNames ?? []))
            {
                await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = name, PolicyName = p });
            }

            foreach (var g in ((await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = name })).Groups ?? []))
            {
                await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = g.GroupName, UserName = name });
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

    /// <summary>
    /// Attach a policy, retrying only MalformedPolicy while freshly created principals propagate.
    /// </summary>
    private static async Task PutBucketPolicy(AmazonS3Client s3, string bucket, JsonNode? document, int timeoutS = 120, int intervalS = 4)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var body = Dumps(document);

        while (true)
        {
            try
            {
                await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = body });
                return;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "MalformedPolicy" || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }
    }

    /// <summary>
    /// An access key for `user`; deleted on cleanup before the user (LIFO).
    /// </summary>
    private static async Task<AccessKey> MintKey(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string user)
    {
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;

        async Task Drop()
        {
            try
            {
                await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = key.AccessKeyId });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(Drop);
        return key;
    }

    /// <summary>
    /// ("OK", result) or (code, message) for a call signed with a fresh key. Only InvalidAccessKeyId, which
    /// S3 answers until the new key replicates, is retried.
    /// </summary>
    private static async Task<(string Code, object? Result)> Signed<T>(Func<Task<T>> fn, int timeoutS = 240, int intervalS = 3)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            AmazonServiceException err = default!;
            try
            {
                return ("OK", await fn());
            }
            catch (AmazonServiceException exc)
            {
                err = exc;
            }

            if (err.ErrorCode != "InvalidAccessKeyId")
            {
                return (err.ErrorCode, err.Message);
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"the minted access key was still unknown to S3 after {timeoutS}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }
}
