// Translated from behavioral/sts/check_assume_role_session_name_unicode_preserved_in_arn.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-session-name-unicode-preserved-in-arn</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionNameUnicodePreservedInArn
{
    /// <summary>
    /// A RoleSessionName using every allowed special character (`^[\w+=,.@-]*$`) is echoed exactly in
    /// AssumedRoleUser.Arn and AssumedRoleId, and GetCallerIdentity through the session reports the same
    /// ARN.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-name-unicode-preserved-in-arn")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sts = ctx.Sts;
        var (roleName, roleArn) = await CreateAssumableRole(
            ctx,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" }),
            });
        await WarmUpAssumeRole(ctx, roleArn);

        var suffix = Py.Head(Guid.NewGuid().ToString("N"), 8);
        var sessionName = $"sim2real+Test=Name,With.Special@Chars-{suffix}";
        Ensure(
            2 <= sessionName.Length && sessionName.Length <= 64,
            $"test bug: constructed session_name length {sessionName.Length} outside [2, 64]");

        var resp = await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName });
        var assumedArn = resp.AssumedRoleUser.Arn;
        var assumedId = resp.AssumedRoleUser.AssumedRoleId;
        Ensure(
            assumedArn.EndsWith($"/{sessionName}", StringComparison.Ordinal),
            $"expected AssumedRoleUser.Arn to end with /{sessionName}, got {assumedArn}");
        Ensure(
            assumedId.EndsWith($":{sessionName}", StringComparison.Ordinal),
            $"expected AssumedRoleUser.AssumedRoleId to end with :{sessionName}, got {assumedId}");

        var identity = await ctx.StsClient(credentials: resp.Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(identity.Arn == assumedArn, $"expected GetCallerIdentity through the assumed session to report {assumedArn}, got {identity.Arn}");
    }

    private static List<IamTag> TagsKv()
    {
        return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }];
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
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Tags = TagsKv(),
        })).Role.Arn;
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
}
