// Translated from behavioral/sts/check_assume_role_foreign_account_role_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-foreign-account-role-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleForeignAccountRoleDenied
{
    /// <summary>
    /// AssumeRole resolves a role by its full ARN including the account: our own assumable role,
    /// re-addressed under an unrelated account id, is denied with AccessDenied while the real ARN keeps
    /// working.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-foreign-account-role-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var roleName = FidelityContext.UniqueName("sim2real-behav-foreign-acct-role-");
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
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Tags = [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }],
        })).Role.Arn;
        ctx.OnCleanup(() => DeleteRoleIfExists(iam, roleName));

        // IAM trust propagation can lag a few seconds after CreateRole, so poll.
        var control = await PollUntil(() => TryAssume(sts, roleArn, "sim2real-behav-ctrl"), r => r is not null, timeoutS: 30.0, intervalS: 2.0);
        Ensure(control!.Credentials is not null, "positive control did not issue credentials");

        // Same role name under an unrelated account: no such role exists there, so it must be
        // denied even though the name resolves to an assumable role in our own account.
        var foreignArn = $"arn:aws:iam::111122223333:role/{roleName}";
        var callerArn = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var (code, message) = await Refusal(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = foreignArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
        }));
        Ensure(code == "AccessDenied", $"expected AccessDenied for a foreign-account role, got {code}");
        Ensure(message == $"User: {callerArn} is not authorized to perform: sts:AssumeRole on resource: {foreignArn}", message);

        // The denial is specific to the account segment; trust propagation is per replica, so poll.
        var control2 = await PollUntil(
            () => TryAssume(sts, roleArn, FidelityContext.UniqueName("sim2real-behav-ctrl2-")),
            r => r is not null,
            timeoutS: 30.0,
            intervalS: 2.0);
        Ensure(control2!.Credentials is not null, "'Credentials' in control_2");
    }

    private static async Task<AssumeRoleResponse?> TryAssume(AmazonSecurityTokenServiceClient stsClient, string roleArn, string sessionName)
    {
        try
        {
            return await stsClient.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode == "AccessDenied")
            {
                return null;
            }

            throw;
        }
    }

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 30.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var result = await probe();

        while (!predicate(result) && FidelityTime.Monotonic() < deadline)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            result = await probe();
        }

        if (!predicate(result))
        {
            throw Fail("condition not met within timeout");
        }

        return result;
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; AssertionError when it succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call SUCCEEDED: {Py.Repr(result)}");

    private static async Task DeleteRoleIfExists(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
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
