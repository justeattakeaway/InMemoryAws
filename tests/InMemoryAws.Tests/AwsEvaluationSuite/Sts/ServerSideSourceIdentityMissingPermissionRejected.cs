// Translated from behavioral/sts/check_server_side_source_identity_missing_permission_rejected.py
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

/// <summary>sts.server-side-source-identity-missing-permission-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ServerSideSourceIdentityMissingPermissionRejected
{
    /// <summary>
    /// Chaining a session with a SourceIdentity into a role whose trust policy lacks sts:SetSourceIdentity
    /// is AccessDenied with its exact message; a sibling role granting it succeeds and carries the source
    /// identity through.
    /// </summary>
    [Test]
    [DisplayName("sts.server-side-source-identity-missing-permission-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var roleAName = FidelityContext.UniqueName("sim2real-srcid-a-");
        var roleBadName = FidelityContext.UniqueName("sim2real-srcid-bad-");
        var roleGoodName = FidelityContext.UniqueName("sim2real-srcid-good-");

        JsonNode? trustA = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:SetSourceIdentity"),
            }),
        };
        var roleAArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleAName,
            AssumeRolePolicyDocument = Dumps(trustA),
            Tags = TagsKv(),
        })).Role.Arn;
        ctx.OnCleanup(() => DeleteRole(iam, roleAName));

        JsonNode? permA = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:SetSourceIdentity"),
                ["Resource"] = new JsonArray($"arn:aws:iam::{accountId}:role/{roleBadName}", $"arn:aws:iam::{accountId}:role/{roleGoodName}"),
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleAName, PolicyName = "assume-targets", PolicyDocument = Dumps(permA) });

        // Bad target: trust policy grants only sts:AssumeRole -- NOT sts:SetSourceIdentity.
        JsonNode? trustBad = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = roleAArn },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleBadArn = await PollUntil(
            () => TryCreateRoleWithPrincipal(iam, roleBadName, Dumps(trustBad), TagsKv()),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        ctx.OnCleanup(() => DeleteRole(iam, roleBadName));

        // Good (control) target: trust policy grants both actions.
        JsonNode? trustGood = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = roleAArn },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:SetSourceIdentity"),
            }),
        };
        var roleGoodArn = await PollUntil(
            () => TryCreateRoleWithPrincipal(iam, roleGoodName, Dumps(trustGood), TagsKv()),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        ctx.OnCleanup(() => DeleteRole(iam, roleGoodName));

        var sourceIdentity = FidelityContext.UniqueName("bob-");
        var hop1SessionName = FidelityContext.UniqueName("hop1-");
        var session1 = await PollUntil(
            () => TryAssume(sts, roleAArn, hop1SessionName, new AssumeRoleRequest { SourceIdentity = sourceIdentity }),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        Ensure(
            session1!.SourceIdentity == sourceIdentity,
            $"hop1 AssumeRole must echo the SourceIdentity it recorded; got {Py.Repr(session1!.SourceIdentity)}");
        var stsHop1 = ctx.StsClient(credentials: session1!.Credentials);

        // Negative: chaining into the bad target is rejected.
        var (code, message) = await Error(() => stsHop1.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleBadArn,
            RoleSessionName = FidelityContext.UniqueName("hop2bad-"),
        }));
        Ensure(
            code == "AccessDenied",
            $"chaining into a target whose trust policy grants sts:AssumeRole but not sts:SetSourceIdentity must be rejected with AccessDenied; got {Py.Repr(code)}");
        // AWS names sts:AssumeRole in the refusal, not the missing sts:SetSourceIdentity grant.
        var expectedMessage = $"User: arn:aws:sts::{accountId}:assumed-role/{roleAName}/{hop1SessionName} is not authorized to perform: sts:AssumeRole on resource: {roleBadArn}";
        Ensure(message == expectedMessage, $"unexpected refusal message: expected {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");

        // Positive control: the sibling role that grants sts:SetSourceIdentity.
        var session2 = await PollUntil(
            () => TryAssume(stsHop1, roleGoodArn!, FidelityContext.UniqueName("hop2good-"), new AssumeRoleRequest()),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        Ensure(
            session2!.SourceIdentity == sourceIdentity,
            $"the sibling target's trust policy grants sts:SetSourceIdentity, so the chained call must succeed and carry the source identity through unchanged; got {Py.Repr(session2!.SourceIdentity)}");

        // Independent read: session2 really belongs to role_good.
        var stsHop2 = ctx.StsClient(credentials: session2!.Credentials);
        var ident2 = await stsHop2.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            ident2.Arn.Contains(roleGoodName, StringComparison.Ordinal),
            $"the chained session must belong to role_good; got caller identity {Py.Repr(ident2.Arn)}");
    }

    private static List<IamTag> TagsKv()
    {
        return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-srcid" }];
    }

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 60.0, double intervalS = 3.0)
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

        throw Fail($"condition not met within {timeoutS}s; last={Py.Repr(last)}");
    }

    /// <summary>
    /// The (Code, Message) of the error fn() raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call succeeded and returned {Py.Repr(result)}");

    private static async Task<AssumeRoleResponse?> TryAssume(AmazonSecurityTokenServiceClient stsClient, string roleArn, string sessionName, AssumeRoleRequest kwargs)
    {
        try
        {
            return await stsClient.AssumeRoleAsync(
                With(kwargs, r =>
                {
                    r.RoleArn = roleArn;
                    r.RoleSessionName = sessionName;
                }));
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode == "AccessDenied")
            {
                return null;
            }

            throw;
        }
    }

    private static async Task<string?> TryCreateRoleWithPrincipal(AmazonIdentityManagementServiceClient iam, string roleName, string trustDocJson, List<IamTag> tagsKv)
    {
        try
        {
            return (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = trustDocJson, Tags = tagsKv })).Role.Arn;
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode == "MalformedPolicyDocument")
            {
                return null;
            }

            throw;
        }
    }

    private static async Task DeleteRole(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
            foreach (var policyName in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []))
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName });
            }

            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }
}
