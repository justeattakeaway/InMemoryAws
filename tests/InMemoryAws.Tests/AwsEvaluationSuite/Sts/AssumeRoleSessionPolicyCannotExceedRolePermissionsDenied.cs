// Translated from behavioral/sts/check_assume_role_session_policy_cannot_exceed_role_permissions_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-session-policy-cannot-exceed-role-permissions-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionPolicyCannotExceedRolePermissionsDenied
{
    // What an error-code helper returns when the call succeeds: equal to no AWS error code.
    private const string Ok = "(no error: the call succeeded)";

    /// <summary>
    /// AssumeRole with an allow-all session policy succeeds, but the credentials stay bounded by the role's
    /// identity policy: s3:ListAllMyBuckets (granted) works, iam:ListUsers (not granted) is AccessDenied --
    /// the excess is intersected away, not rejected at assume time.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-policy-cannot-exceed-role-permissions-denied")]
    [KnownFidelityGap(FidelityGap.Other, "the check expects the denial without the pointer to its authorization details, which the suite's other IAM checks expect and the cloud sends")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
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
                ["Action"] = "sts:AssumeRole",
            }),
        };
        JsonNode? identityPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("s3:ListAllMyBuckets", "sts:GetCallerIdentity"),
                ["Resource"] = "*",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Tags = [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = "perm", PolicyDocument = Dumps(identityPolicy) });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = "perm" }));

        // IAM role trust/identity policies are eventually consistent; warm up with a plain
        // AssumeRole (no session policy) retried until it succeeds.
        await WarmUpAssumeRole(ctx, roleArn, new AssumeRoleRequest());

        // Session policy tries to grant everything -- strictly more than the role's own
        // identity policy (which only allows s3:ListAllMyBuckets + sts:GetCallerIdentity).
        JsonNode? overBroadSessionPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "*", ["Resource"] = "*" }),
        };
        // A replica that has not seen the new trust policy can still refuse the first scoped call.
        var sessionName = FidelityContext.UniqueName("sess-");
        var creds = await WarmUpAssumeRole(ctx, roleArn, new AssumeRoleRequest { Policy = Dumps(overBroadSessionPolicy) }, sessionName: sessionName);

        var assumedS3 = ctx.S3Client(credentials: creds);
        var assumedIam = ctx.IamClient(credentials: creds);

        // Positive control: proves the credentials are live, not a session broken outright.
        await PollUntil(
            () => ErrorCode(() => assumedS3.ListBucketsAsync(new ListBucketsRequest())),
            code => code == Ok,
            timeoutS: 20.0,
            intervalS: 2.0);

        // iam:ListUsers is outside the role's identity policy, so the session's "*" cannot grant it.
        var (code, message) = await Error(() => assumedIam.ListUsersAsync(new ListUsersRequest()));
        var allowedCodes = new List<string> { "AccessDenied" };
        var msg = $"code={Py.Repr(code)}";
        Ensure(allowedCodes.Contains(code!), msg);
        Ensure(
            message == $"User: arn:aws:sts::{accountId}:assumed-role/{roleName}/{sessionName} is not authorized to perform: iam:ListUsers on resource: arn:aws:iam::{accountId}:user/ because no identity-based policy allows the iam:ListUsers action",
            message ?? "");
    }

    private static async Task<string?> ErrorCode<T>(Func<Task<T>> fn)
    {
        return (await Error(fn)).Item1;
    }

    /// <summary>
    /// (code, message) of the ClientError fn raises, or (_OK, None) when it succeeds.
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

    private static async Task<Credentials> WarmUpAssumeRole(FidelityContext ctx, string roleArn, AssumeRoleRequest kwargs, double timeoutS = 45.0, double intervalS = 3.0, string sessionName = "warmup")
    {
        var sts = ctx.Sts;
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastExc = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return (await sts.AssumeRoleAsync(
                    With(kwargs, r =>
                    {
                        r.RoleArn = roleArn;
                        r.RoleSessionName = sessionName;
                    }))).Credentials;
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
}
