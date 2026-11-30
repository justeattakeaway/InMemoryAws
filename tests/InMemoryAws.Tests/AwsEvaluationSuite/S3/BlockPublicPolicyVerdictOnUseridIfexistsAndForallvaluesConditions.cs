// Translated from behavioral/s3/check_block_public_policy_verdict_on_userid_ifexists_and_forallvalues_conditions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.block-public-policy-verdict-on-userid-ifexists-and-forallvalues-conditions</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class BlockPublicPolicyVerdictOnUseridIfexistsAndForallvaluesConditions
{
    private const string Check = "block-public-policy-verdict-on-userid-ifexists-and-forallvalues-conditions";
    private static readonly TimeSpan Pace = TimeSpan.FromSeconds(2);

    /// <summary>The grant reads only a prefix the bucket never holds: an accepted policy exposes nothing.</summary>
    private const string EmptyPrefix = "nothing-here/";
    private const string FakeVpc = "vpc-0a1b2c3d4e5f60718";

    /// <summary>
    /// (variant, condition builder, expected): "accepted" means S3 stores the policy and reports it
    /// non-public; "refused" means BlockPublicPolicy refuses the PUT.
    /// </summary>
    private static readonly (string Variant, Func<string, string, JsonObject?> Condition, string Expected)[] Variants =
    [
        ("userid-role-sessions", (roleId, _) => new JsonObject { ["StringLike"] = new JsonObject { ["aws:userid"] = $"{roleId}:*" } }, "accepted"),
        ("source-account-ifexists", (_, account) => new JsonObject { ["StringEqualsIfExists"] = new JsonObject { ["aws:SourceAccount"] = account } }, "refused"),
        ("source-vpc-forallvalues", (_, _) => new JsonObject { ["ForAllValues:StringEquals"] = new JsonObject { ["aws:SourceVpc"] = FakeVpc } }, "refused"),
        ("source-account-equals", (_, account) => new JsonObject { ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = account } }, "accepted"),
        ("no-condition", (_, _) => null, "refused"),
    ];

    /// <summary>
    /// AWS may append where to read a denial's full authorization details; the decision's own wording ends
    /// before that suffix, which carries a per-request id.
    /// </summary>
    [GeneratedRegex(@"\. Go to https://\S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \S+$")]
    private static partial Regex Details();

    /// <summary>
    /// BlockPublicPolicy judges a Principal "*" grant by its condition: a role's `aws:userid` `&lt;RoleId&gt;:*`
    /// pattern and a fixed `aws:SourceAccount` are non-public and stored, while `StringEqualsIfExists`,
    /// `ForAllValues` on a single-valued key and no condition are refused.
    /// </summary>
    [Test]
    [DisplayName("s3.block-public-policy-verdict-on-userid-ifexists-and-forallvalues-conditions")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var account = ctx.Account;
        var s3 = ctx.S3;
        var callerArn = ctx.CallerArn;

        var bucket = FidelityContext.UniqueName("sim2real-behav-bppverdict-");
        await S3Fidelity.CreateNamedBucket(ctx, bucket);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await FidelityTime.Delay(Pace);
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await FidelityTime.Delay(Pace);
        await s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest
        {
            BucketName = bucket,
            PublicAccessBlockConfiguration = S3Fidelity.Block(acls: true, ignoreAcls: true, policy: true, restrict: true),
        });
        var block = (await s3.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = bucket })).PublicAccessBlockConfiguration;
        Ensure(block.BlockPublicPolicy == true, $"precondition: the bucket's BlockPublicPolicy must read back true, got BlockPublicPolicy={Py.Repr(block.BlockPublicPolicy)}");

        // The role exists only to give the aws:userid pattern a real role id. IAM is not emulated: the id
        // is minted in IAM's shape, and S3 never resolves it.
        await FidelityTime.Delay(Pace);
        var roleId = S3Fidelity.RoleId();
        ctx.OnCleanup(async () =>
        {
            try
            {
                await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
            }
            catch (AmazonS3Exception ex) when (ex.ErrorCode is "NoSuchBucket" or "NoSuchBucketPolicy")
            {
            }
        });

        var observed = new Dictionary<string, string>();
        foreach (var (variant, condition, _) in Variants)
        {
            var statement = new JsonObject
            {
                ["Sid"] = "ReadEmptyPrefix",
                ["Effect"] = "Allow",
                ["Principal"] = "*",
                ["Action"] = "s3:GetObject",
                ["Resource"] = $"arn:aws:s3:::{bucket}/{EmptyPrefix}*",
            };
            if (condition(roleId, account) is { } cond)
            {
                statement["Condition"] = cond;
            }

            var doc = new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(statement) }.ToJsonString();
            await FidelityTime.Delay(Pace); // pacing between mutating calls
            var error = await FidelityContext.CaptureError(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = doc }));
            if (error is not null)
            {
                observed[variant] = S3Fidelity.Repr((error.Code, Plain(error.Message ?? string.Empty)));
                continue;
            }

            var isPublic = await S3Fidelity.PolicyIsPublic(s3, bucket);
            observed[variant] = $"('stored', {{'IsPublic': {Py.Repr(isPublic)}}})";
            await FidelityTime.Delay(Pace);
            await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
            await AwaitNoPolicy(ctx, bucket);
        }

        var refusal = S3Fidelity.Repr((
            "AccessDenied",
            $"User: {callerArn} is not authorized to perform: s3:PutBucketPolicy on resource: " +
            $"\"arn:aws:s3:::{bucket}\" because public policies are prevented by the " +
            "BlockPublicPolicy setting in S3 Block Public Access."));
        foreach (var (variant, _, expected) in Variants)
        {
            var want = expected == "accepted" ? "('stored', {'IsPublic': False})" : refusal;
            Ensure(
                observed[variant] == want,
                $"variant {variant}: expected {want}, got {observed[variant]}; " +
                $"every variant: {{{string.Join(", ", observed.Select(p => $"{Py.Repr(p.Key)}: {p.Value}"))}}}");
        }

        // A refused PUT stored nothing: after the last variant the bucket holds no policy at all.
        var left = await PolicyOrNone(ctx, bucket);
        Ensure(left is null, $"the bucket must hold no policy after the variants, got {Py.Repr(left)}");

        // No object was ever written, so even a stored grant had nothing to read.
        var listed = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).KeyCount;
        Ensure(listed == 0, $"the bucket must stay empty, ListObjectsV2 KeyCount={Py.Repr(listed)}");
    }

    /// <summary><c>_plain(message)</c>: a denial message without the per-request authorization-details suffix.</summary>
    private static string Plain(string message) => Details().Replace(message, string.Empty);

    /// <summary>
    /// <c>_policy_or_none(s3, bucket)</c>: the bucket's policy, or null for <c>NoSuchBucketPolicy</c>,
    /// which the .NET SDK answers as an empty success, so it is read off the wire.
    /// </summary>
    private static async Task<string?> PolicyOrNone(FidelityContext ctx, string bucket)
    {
        var (status, code, _) = await S3Fidelity.Raw(ctx, "GET", $"{bucket}?policy");
        if (status < 300)
        {
            return (await ctx.S3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy;
        }

        return code == "NoSuchBucketPolicy" ? null : throw Fail($"GetBucketPolicy answered {status} {Py.Repr(code)}");
    }

    /// <summary><c>_await_no_policy(ctx, s3, bucket)</c>: bounded read-after-delete poll, so the next variant starts from no policy.</summary>
    private static async Task AwaitNoPolicy(FidelityContext ctx, string bucket)
    {
        var cap = Math.Max(1.0, Math.Min(60.0, ctx.TimeLeftSeconds - 5.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var last = await PolicyOrNone(ctx, bucket);
            if (last is null)
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds >= cap)
            {
                throw Fail($"the deleted bucket policy still reads back after {cap}s: {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
