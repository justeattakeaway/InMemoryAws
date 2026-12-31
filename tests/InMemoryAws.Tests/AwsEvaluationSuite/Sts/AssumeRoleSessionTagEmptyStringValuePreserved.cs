// Translated from behavioral/sts/check_assume_role_session_tag_empty_string_value_preserved.py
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

/// <summary>sts.assume-role-session-tag-empty-string-value-preserved</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionTagEmptyStringValuePreserved
{
    // What an error-code helper returns when the call succeeds: equal to no AWS error code.
    private const string Ok = "(no error: the call succeeded)";

    /// <summary>
    /// A session tag with an empty-string value is preserved as present-but-empty: an
    /// `aws:PrincipalTag/&lt;key&gt;` StringEquals "" condition allows it, while a session without the tag
    /// has no such key and is AccessDenied.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-tag-empty-string-value-preserved")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a condition on a session tag never refuses ListBuckets")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var tagKey = "sim2real-empty-tag";
        JsonNode? identityPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:ListAllMyBuckets",
                ["Resource"] = "*",
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { [$"aws:PrincipalTag/{tagKey}"] = "" } },
            }),
        };
        var (roleName, roleArn) = await CreateAssumableRole(ctx, identityPolicy?.DeepClone());
        await WarmUpAssumeRole(ctx, roleArn);

        var sts = ctx.Sts;

        // No tag passed at all: aws:PrincipalTag/<key> does not exist as a context key, so the
        // StringEquals condition never matches -> implicit deny.
        var respNoTag = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sess-notag-"),
        });
        var s3NoTag = ctx.S3Client(credentials: respNoTag.Credentials);
        var (code, message) = await Error(() => s3NoTag.ListBucketsAsync(new ListBucketsRequest()));
        Ensure(
            code == "AccessDenied",
            $"an absent aws:PrincipalTag/{tagKey} must not satisfy a StringEquals condition; expected AccessDenied, got {Py.Repr(code)}");
        var expected = ListBucketsDeniedMessage(respNoTag.AssumedRoleUser.Arn);
        Ensure(message == expected, $"expected {Py.Repr(expected)}, got {Py.Repr(message)}");

        // Tag passed with an explicit empty-string value: the context key now exists and
        // equals "" -> StringEquals matches -> allowed.
        var respEmptyTag = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sess-emptytag-"),
            Tags = [new StsTag { Key = tagKey, Value = "" }],
        });
        var s3EmptyTag = ctx.S3Client(credentials: respEmptyTag.Credentials);
        await PollUntil(
            async () => (await Error(() => s3EmptyTag.ListBucketsAsync(new ListBucketsRequest()))).Item1,
            code => code == Ok,
            timeoutS: 20.0,
            intervalS: 2.0);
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
