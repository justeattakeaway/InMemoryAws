using System.Text;
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The estate ten <c>iam__s3</c> checks build and each Python file inlines: one hardened bucket holding a
/// seeded JSON object, a DEV user its bucket policy names, and a STAGING user it does not. Neither user gets
/// an identity policy. Access keys are minted by the checks that sign as a user.
/// </summary>
public sealed class S3ProfileEstate
{
    /// <summary>The key of the one seeded object.</summary>
    public const string SeedKey = "test-data.json";

    private readonly FidelityContext _ctx;

    private S3ProfileEstate(FidelityContext ctx) => _ctx = ctx;

    public required string Bucket { get; init; }

    /// <summary>The seeded object's bytes.</summary>
    public required byte[] Body { get; init; }

    /// <summary>The seeded object's version.</summary>
    public required string? Version { get; init; }

    /// <summary>The bucket policy as put.</summary>
    public required JsonObject Policy { get; init; }

    /// <summary>The name of the user the bucket policy grants.</summary>
    public required string Dev { get; init; }

    public required string DevArn { get; init; }

    /// <summary>The name of the user no policy grants anything.</summary>
    public required string Stg { get; init; }

    public required string StgArn { get; init; }

    /// <summary><c>_build_estate(ctx, s3, iam)</c>.</summary>
    public static async Task<S3ProfileEstate> Build(FidelityContext ctx, string check)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-bap-");
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = IamFidelity.S3Tags(Tags(check)) });
        await Harden(s3, bucket);
        var body = SeedBody();
        var put = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = SeedKey,
            InputStream = new MemoryStream(body),
            ContentType = "application/json",
        });
        var (dev, devArn) = await MintUser(ctx, "sim2real-bap-dev-", check);
        var (stg, stgArn) = await MintUser(ctx, "sim2real-bap-stg-", check);
        var policy = EstatePolicy(bucket, devArn);
        await PutBucketPolicy(s3, bucket, policy);
        return new S3ProfileEstate(ctx)
        {
            Bucket = bucket,
            Body = body,
            Version = put.VersionId,
            Policy = policy,
            Dev = dev,
            DevArn = devArn,
            Stg = stg,
            StgArn = stgArn,
        };
    }

    /// <summary>An S3 client signing with a new access key of <paramref name="user"/>, deleted on cleanup (before the user: LIFO).</summary>
    public async Task<AmazonS3Client> SignInAs(string user)
    {
        var iam = _ctx.Iam;
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        _ctx.OnCleanup(() => IamFidelity.Ignore(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = key.AccessKeyId }),
            "NoSuchEntity"));
        return _ctx.S3Client(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));
    }

    /// <summary>
    /// The seeded JSON document, timestamped at run time exactly as the CDK app timestamps it at synth time.
    /// </summary>
    public static byte[] SeedBody() => Encoding.UTF8.GetBytes(IamFidelity.Dumps(new JsonObject
    {
        ["message"] = "Profile access test file",
        ["timestamp"] = FidelityTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        ["testData"] = new JsonObject { ["id"] = 1, ["status"] = "active" },
    }));

    /// <summary>The bucket policy: CDK's <c>enforceSSL: true</c> Deny plus one named grant for the DEV user.</summary>
    private static JsonObject EstatePolicy(string bucket, string devArn) => new()
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(
            new JsonObject
            {
                ["Sid"] = "DenyInsecureTransport",
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = "*" },
                ["Action"] = "s3:*",
                ["Resource"] = new JsonArray($"arn:aws:s3:::{bucket}", $"arn:aws:s3:::{bucket}/*"),
                ["Condition"] = new JsonObject { ["Bool"] = new JsonObject { ["aws:SecureTransport"] = "false" } },
            },
            new JsonObject
            {
                ["Sid"] = "AllowDevProfileRead",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = devArn },
                ["Action"] = new JsonArray("s3:GetObject", "s3:ListBucket"),
                ["Resource"] = new JsonArray($"arn:aws:s3:::{bucket}", $"arn:aws:s3:::{bucket}/*"),
            }),
    };

    /// <summary>The CDK bucket's declared posture: versioned, SSE-S3, every Block Public Access flag on.</summary>
    private static async Task Harden(AmazonS3Client s3, string bucket)
    {
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest
        {
            BucketName = bucket,
            VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
        });
        await s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
            {
                ServerSideEncryptionRules =
                [
                    new ServerSideEncryptionRule
                    {
                        ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AES256 },
                    },
                ],
            },
        });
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
    }

    /// <summary>Create one IAM user and register its teardown immediately.</summary>
    public static async Task<(string Name, string Arn)> MintUser(FidelityContext ctx, string prefix, string check)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName(prefix);
        var arn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Tags = Tags(check) })).User.Arn;
        ctx.OnCleanup(() => IamFidelity.Ignore(() => DropUser(iam, name), "NoSuchEntity"));
        return (name, arn);
    }

    /// <summary>Teardown: everything that makes DeleteUser raise DeleteConflict goes first.</summary>
    private static async Task DropUser(AmazonIdentityManagementServiceClient iam, string name)
    {
        foreach (var key in (await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = name })).AccessKeyMetadata ?? [])
        {
            await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = name, AccessKeyId = key.AccessKeyId });
        }

        foreach (var policy in (await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = name })).PolicyNames ?? [])
        {
            await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = name, PolicyName = policy });
        }

        foreach (var policy in (await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = name })).AttachedPolicies ?? [])
        {
            await iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = name, PolicyArn = policy.PolicyArn });
        }

        foreach (var group in (await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = name })).Groups ?? [])
        {
            await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = group.GroupName, UserName = name });
        }

        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = name });
    }

    private static List<Amazon.IdentityManagement.Model.Tag> Tags(string check) =>
    [
        new() { Key = "sim2real:managed", Value = "true" },
        new() { Key = "sim2real", Value = check },
    ];

    /// <summary>
    /// Attach the bucket policy, retrying only the just-created-principal race: S3 answers MalformedPolicy
    /// ("Invalid principal in policy") until a fresh IAM user has propagated.
    /// </summary>
    public static async Task PutBucketPolicy(AmazonS3Client s3, string bucket, JsonNode document, double timeoutS = 120, double intervalS = 4)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var body = IamFidelity.Dumps(document);
        var deadline = FidelityTime.Monotonic() + timeoutS;
        while (true)
        {
            var error = await FidelityContext.CaptureError(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = body }));
            if (error is null)
            {
                return;
            }

            if (error.Code != "MalformedPolicy" || FidelityTime.Monotonic() >= deadline)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary>Bounded poll. RAISES on timeout -- never returns its last value on failure.</summary>
    public static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, string description)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(predicate);
        var deadline = FidelityTime.Monotonic() + timeoutS;
        object? last = null;
        while (FidelityTime.Monotonic() < deadline)
        {
            var value = await probe();
            if (predicate(value))
            {
                return value;
            }

            last = value;
            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"{description} not met within {timeoutS}s; last {Py.Repr(last)}");
    }

    /// <summary>
    /// Run a call signed with a freshly minted key, retrying ONE specific refusal: S3 answers
    /// InvalidAccessKeyId until IAM's replica reaches the front end that serves the request -- and,
    /// measured on real AWS, a key that has already worked once can still draw InvalidAccessKeyId from
    /// another front end seconds later. Returns ("OK", result, null) or (code, null, message) for any other
    /// answer, which the caller asserts exactly. A key that never becomes known raises.
    /// </summary>
    public static async Task<(string Code, T? Result, string? Message)> Signed<T>(Func<Task<T>> call, double timeoutS = 240, double intervalS = 3)
        where T : class
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        while (true)
        {
            var (result, error) = await FidelityContext.Capture(call);
            if (error is null)
            {
                return ("OK", result, null);
            }

            var code = error.Code ?? "NO_ERROR_CODE";
            if (code != "InvalidAccessKeyId")
            {
                return (code, null, error.Message);
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"the minted access key was still unknown to S3 after {timeoutS}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary>The object's bytes, or the error code (a string, which never equals a bytes body).</summary>
    public static async Task<object> Read(AmazonS3Client client, string bucket, string key, string? versionId = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        var (code, body, _) = await Signed(async () => await S3Fidelity.ReadBody(
            await client.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = versionId })));
        return body ?? (object)code;
    }
}
