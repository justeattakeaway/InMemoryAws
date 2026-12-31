// Translated from behavioral/iam__s3/check_bucket_policy_max_keys_condition_admits_a_capped_listing_and_refuses_a_larger_one.py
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

/// <summary>iam__s3.bucket-policy-max-keys-condition-admits-a-capped-listing-and-refuses-a-larger-one</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicyMaxKeysConditionAdmitsACappedListingAndRefusesALargerOne
{
    private const string Check = "bucket-policy-max-keys-condition-admits-a-capped-listing-and-refuses-a-larger-one";

    private const string Key = "test-data.json";
    private static readonly byte[] Body = "{\"message\": \"Profile access test file\", \"testData\": {\"id\": 1, \"status\": \"active\"}}"u8.ToArray();

    private static readonly List<IamTag> Tags =
    [
        new IamTag { Key = "sim2real:managed", Value = "true" },
        new IamTag { Key = "sim2real", Value = Check },
    ];

    /// <summary>
    /// A bucket-policy ListBucket grant capped by NumericLessThanEquals s3:max-keys admits a listing within
    /// the cap and refuses one above it. Raising the cap admits the identical larger listing, so the
    /// refusal is the condition and nothing else. Reference:
    /// https://docs.aws.amazon.com/service-authorization/latest/reference/list_amazons3.html
    /// </summary>
    [Test]
    [DisplayName("iam__s3.bucket-policy-max-keys-condition-admits-a-capped-listing-and-refuses-a-larger-one")]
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
        var (dev, devArn) = await MintUser(ctx, iam, "sim2real-bap-dev-");
        var key = await MintKey(ctx, iam, dev);
        var asDev = ctx.S3Client(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        JsonNode? Policy(int cap)
        {
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Sid"] = "CappedList",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = devArn },
                    ["Action"] = "s3:ListBucket",
                    ["Resource"] = $"arn:aws:s3:::{bucket}",
                    ["Condition"] = new JsonObject { ["NumericLessThanEquals"] = new JsonObject { ["s3:max-keys"] = $"{cap}" } },
                }),
            };
        }

        async Task<(string Code, object? Result)> Listing(int maxKeys)
        {
            return await Signed(
                async () => ((await asDev.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, MaxKeys = maxKeys })).S3Objects ?? []).Select(o => o.Key).ToList());
        }

        await PutBucketPolicy(s3, bucket, Policy(10));
        var capped = await Poll(
            () => Listing(5),
            r => r.Code == "OK",
            timeoutS: 240,
            intervalS: 5,
            description: "the capped grant admits a MaxKeys=5 listing");
        Ensure(Py.Equal(capped, ("OK", new List<string> { Key })), $"a listing within the cap must show the one key; got {Py.Repr(capped)}");

        var over = await Listing(100);
        var want = ("AccessDenied", $"User: {devArn} is not authorized to perform: s3:ListBucket on resource: \"arn:aws:s3:::{bucket}\" because no identity-based policy allows the s3:ListBucket action");
        Ensure(Py.Equal(over, want), $"MaxKeys=100 above a cap of 10 must be refused {Py.Repr(want)}; got {Py.Repr(over)}");

        await PutBucketPolicy(s3, bucket, Policy(100));
        var raised = await Poll(
            () => Listing(100),
            r => r.Code == "OK",
            timeoutS: 240,
            intervalS: 5,
            description: "the raised cap admits the identical MaxKeys=100 listing");
        Ensure(Py.Equal(raised, ("OK", new List<string> { Key })), $"the identical listing must now succeed; got {Py.Repr(raised)}");
    }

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
