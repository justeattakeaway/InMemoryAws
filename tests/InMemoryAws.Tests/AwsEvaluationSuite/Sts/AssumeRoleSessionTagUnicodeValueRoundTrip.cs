// Translated from behavioral/sts/check_assume_role_session_tag_unicode_value_round_trip.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-session-tag-unicode-value-round-trip</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionTagUnicodeValueRoundTrip
{
    // What an error-code helper returns when the call succeeds: equal to no AWS error code.
    private const string Ok = "(no error: the call succeeded)";

    /// <summary>
    /// A multi-byte unicode session tag value survives AssumeRole unchanged: an exact-match
    /// `aws:PrincipalTag/&lt;key&gt;` condition allows it and denies an ASCII look-alike, and
    /// GetCallerIdentity through the session reports the session's own ARN.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-tag-unicode-value-round-trip")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a condition on a session tag never refuses ListBuckets")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var tagKey = "sim2real-unicode-tag";
        // "café-日本語-Ω"
        var expectedValue = "caf\u00e9-\u65e5\u672c\u8a9e-\u03a9";
        JsonNode? identityPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:ListAllMyBuckets",
                ["Resource"] = "*",
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { [$"aws:PrincipalTag/{tagKey}"] = expectedValue } },
            }),
        };
        var (roleName, roleArn) = await CreateAssumableRole(ctx, identityPolicy?.DeepClone());
        await WarmUpAssumeRole(ctx, roleArn);

        var sts = ctx.Sts;

        // Exact unicode value round-trips through the tag and satisfies the condition.
        var resp = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sess-unicode-"),
            Tags = [new StsTag { Key = tagKey, Value = expectedValue }],
        });
        var creds = resp.Credentials;
        var s3Client = ctx.S3Client(credentials: creds);
        await PollUntil(
            async () => (await Error(() => s3Client.ListBucketsAsync(new ListBucketsRequest()))).Item1,
            code => code == Ok,
            timeoutS: 20.0,
            intervalS: 2.0);

        var identity = await ctx.StsClient(credentials: creds).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            identity.Arn == resp.AssumedRoleUser.Arn,
            $"GetCallerIdentity through the session reported {Py.Repr(identity.Arn)}, expected it to match the session's own AssumedRoleUser.Arn {Py.Repr(resp.AssumedRoleUser.Arn)}");

        // A different (ASCII, non-matching) tag value on a fresh session over the same
        // already-warmed-up role must NOT satisfy the exact-unicode condition.
        var respMismatch = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sess-mismatch-"),
            Tags = [new StsTag { Key = tagKey, Value = "cafe-nihongo-omega" }],
        });
        var s3Mismatch = ctx.S3Client(credentials: respMismatch.Credentials);
        var (code, message) = await Error(() => s3Mismatch.ListBucketsAsync(new ListBucketsRequest()));
        Ensure(
            code == "AccessDenied",
            $"a session tag value that does not match the policy condition's exact unicode string must deny s3:ListAllMyBuckets with AccessDenied; got {Py.Repr(code)}");
        var expected = ListBucketsDeniedMessage(respMismatch.AssumedRoleUser.Arn);
        Ensure(message == expected, $"expected {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    private static async Task<(string, string)> CreateAssumableRole(FidelityContext ctx, JsonNode? identityPolicyDocument)
    {
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(trustPolicy) })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "perm",
            PolicyDocument = Dumps(identityPolicyDocument),
        });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = "perm" }));
        return (roleName, roleArn);
    }

    private static async Task<Credentials> WarmUpAssumeRole(FidelityContext ctx, string roleArn, double timeoutS = 45.0, double intervalS = 3.0)
    {
        var sts = ctx.Sts;
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastExc = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "warmup" })).Credentials;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                lastExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"role never became assumable within {timeoutS}s: {lastExc?.Message}");
    }

    /// <summary>
    /// `(code, message)` of the error `fn()` raises, or `(_OK, None)` when it succeeds.
    /// </summary>
    private static async Task<(string?, string?)> Error(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, exc.Message);
        }

        return (Ok, null);
    }

    private static string ListBucketsDeniedMessage(string sessionArn)
    {
        return $"User: {sessionArn} is not authorized to perform: s3:ListAllMyBuckets because no identity-based policy allows the s3:ListAllMyBuckets action";
    }

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS)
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

        if (!predicate(last))
        {
            throw Fail($"condition not met within {timeoutS}s (last={Py.Repr(last)})");
        }

        return last;
    }
}
