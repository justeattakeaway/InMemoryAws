// Translated from behavioral/iam__s3/check_bucket_policy_principal_list_with_one_nonexistent_user_rejected_whole.py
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

/// <summary>iam__s3.bucket-policy-principal-list-with-one-nonexistent-user-rejected-whole</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicyPrincipalListWithOneNonexistentUserRejectedWhole
{
    private const string Check = "bucket-policy-principal-list-with-one-nonexistent-user-rejected-whole";

    private static readonly List<IamTag> Tags =
    [
        new IamTag { Key = "sim2real:managed", Value = "true" },
        new IamTag { Key = "sim2real", Value = Check },
    ];

    /// <summary>
    /// A Principal list naming one real user and one nonexistent user is refused MalformedPolicy as a
    /// whole. S3 resolves every principal in the list, so the real user is not granted either and the
    /// policy in force is kept.
    /// </summary>
    [Test]
    [DisplayName("iam__s3.bucket-policy-principal-list-with-one-nonexistent-user-rejected-whole")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var bucket = await MakeBucket(ctx, s3, "sim2real-bap-");
        var (_, devArn) = await MintUser(ctx, iam, "sim2real-bap-dev-");
        var (_, stgArn) = await MintUser(ctx, iam, "sim2real-bap-stg-");
        var ghost = $"arn:aws:iam::{ctx.Account}:user/" + FidelityContext.UniqueName("sim2real-bap-ghost-");

        JsonNode? Policy(JsonNode? principals)
        {
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Sid"] = "ProfileRead",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = principals?.DeepClone() },
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = $"arn:aws:s3:::{bucket}/*",
                }),
            };
        }

        // Positive control: the same two-principal shape naming two real users is accepted. Right after
        // the users are minted, S3 may echo a principal by its unique id until the ARN resolves; poll
        // for that resolution so the control asserts the steady-state representation, not the race.
        await PutBucketPolicy(s3, bucket, Policy(new JsonArray(devArn, stgArn)));
        var before = await Poll(
            async () => (await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy,
            doc => Principals(JsonNode.Parse(doc!), "ProfileRead").SetEquals([devArn, stgArn]),
            timeoutS: 120,
            intervalS: 4,
            description: "the accepted policy resolves both principals to their ARNs");
        var granted = Principals(JsonNode.Parse(before!), "ProfileRead");
        Ensure(
            granted.SetEquals([devArn, stgArn]),
            $"the accepted list must be stored naming both real users; got {granted.Count} principal(s), dev present {Py.Repr(granted.Contains(devArn))}, staging present {Py.Repr(granted.Contains(stgArn))}");

        var got = await Error(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucket,
            Policy = Dumps(Policy(new JsonArray(stgArn, ghost))),
        }));
        Ensure(
            got == ("MalformedPolicy", "Invalid principal in policy"),
            $"a list holding one nonexistent user must be refused ('MalformedPolicy', 'Invalid principal in policy'); got {Py.Repr(got)}");

        var after = (await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy;
        var kept = Principals(JsonNode.Parse(after), "ProfileRead");
        Ensure(
            Py.Equal(NormalizedStatements(after), NormalizedStatements(before!)) && kept.SetEquals([devArn, stgArn]),
            $"the refused write must leave the accepted policy statement unchanged (S3 does not promise Principal.AWS array order across reads, so compare it as a set); stored now names {kept.Count} principal(s), ghost present {Py.Repr(kept.Any(x => Py.Equal(x, ghost)))}, statements equal {Py.Repr(Py.Equal(
                NormalizedStatements(after),
                NormalizedStatements(before!)))}");
    }

    /// <summary>
    /// The AWS principals of statement `sid`, as a set whether stored as a string or a list.
    /// </summary>
    private static HashSet<string> Principals(JsonNode? policy, string sid)
    {
        var found = policy!["Statement"]!.AsArray().Where(s => (string?)s?["Sid"] == sid).ToList();
        Ensure(found.Count == 1, $"exactly one statement {Py.Repr(sid)} must be stored; got {Py.Repr(found)}");
        JsonNode? aws = found[0]!["Principal"]!["AWS"];
        return Py.IsString(aws) ? [aws!.GetValue<string>()] : aws!.AsArray().Select(x => x!.GetValue<string>()).ToHashSet();
    }

    /// <summary>
    /// The policy's statements with every multi-valued `Principal.AWS` list sorted: S3 does not keep that
    /// array's element order stable across reads of the same unchanged policy.
    /// </summary>
    private static JsonNode? NormalizedStatements(string policyText)
    {
        JsonNode? statements = JsonNode.Parse(policyText)!["Statement"];

        foreach (var stmt in statements!.AsArray())
        {
            var aws = stmt?["Principal"]?["AWS"];

            if (aws is JsonArray)
            {
                stmt!["Principal"]!["AWS"] = ToJson(aws!.AsArray().Select(x => x!.GetValue<string>()).Order(StringComparer.Ordinal).ToList());
            }
        }

        return statements;
    }

    /// <summary>
    /// The (code, message) of the ClientError fn() raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it succeeded and returned {Py.Repr(result)}");

    /// <summary>
    /// Bounded poll on an observable condition; raises on timeout.
    /// </summary>
    private static async Task<string?> Poll(Func<Task<string?>> probe, Func<string?, bool> predicate, double timeoutS, double intervalS, string description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? last = null;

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
}
