// Translated from behavioral/sts/check_server_side_assumed_role_arn_includes_original_session_name_through_chain.py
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

/// <summary>sts.server-side-assumed-role-arn-includes-original-session-name-through-chain</summary>
[Category("AwsEvaluationSuite")]
public sealed class ServerSideAssumedRoleArnIncludesOriginalSessionNameThroughChain
{
    /// <summary>
    /// Each hop of a role chain gets a server-generated AssumedRoleUser.Arn embedding THAT hop's own
    /// RoleSessionName -- the second hop's Arn reflects its own session name, not the first hop's, even
    /// though the underlying credentials originated from the first hop.
    /// </summary>
    [Test]
    [DisplayName("sts.server-side-assumed-role-arn-includes-original-session-name-through-chain")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var partition = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.Split(":").ToList()[1];

        var roleAName = FidelityContext.UniqueName("sim2real-chainarn-a-");
        var roleBName = FidelityContext.UniqueName("sim2real-chainarn-b-");

        JsonNode? trustA = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{accountId}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleAArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleAName,
            AssumeRolePolicyDocument = Dumps(trustA),
            Tags = ManagedTags(),
        })).Role.Arn;
        ctx.OnCleanup(() => DeleteRole(iam, roleAName));

        JsonNode? permA = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "sts:AssumeRole",
                ["Resource"] = $"arn:{partition}:iam::{accountId}:role/{roleBName}",
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleAName, PolicyName = "assume-b", PolicyDocument = Dumps(permA) });

        JsonNode? trustB = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = roleAArn },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleBArn = await PollUntil(
            () => TryCreateRoleWithPrincipal(iam, roleBName, Dumps(trustB), ManagedTags()),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        ctx.OnCleanup(() => DeleteRole(iam, roleBName));

        var hop1SessionName = FidelityContext.UniqueName("hop1session-");
        var hop2SessionName = FidelityContext.UniqueName("hop2session-");
        Ensure(hop1SessionName != hop2SessionName, Py.Repr((hop1SessionName, hop2SessionName)));

        var session1 = await PollUntil(
            () => TryAssume(sts, roleAArn, hop1SessionName, new AssumeRoleRequest()),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        var expectedArn1 = $"arn:{partition}:sts::{accountId}:assumed-role/{roleAName}/{hop1SessionName}";
        Ensure(
            session1!.AssumedRoleUser.Arn == expectedArn1,
            $"expected {expectedArn1}, AssumeRole returned {Py.Repr(session1!.AssumedRoleUser.Arn)}");

        var stsHop1 = ctx.StsClient(credentials: session1!.Credentials);
        // Independent read at the hop-1 destination: GetCallerIdentity, not AssumeRole's own
        // response, must agree that this session really is role A's, under hop1's session name.
        var ident1 = await stsHop1.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(ident1.Arn == expectedArn1, $"expected {expectedArn1}, GetCallerIdentity on hop-1 session returned {Py.Repr(ident1.Arn)}");

        var session2 = await PollUntil(
            () => TryAssume(stsHop1, roleBArn!, hop2SessionName, new AssumeRoleRequest()),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        var expectedArn2 = $"arn:{partition}:sts::{accountId}:assumed-role/{roleBName}/{hop2SessionName}";
        Ensure(
            session2!.AssumedRoleUser.Arn == expectedArn2,
            $"expected {expectedArn2}, AssumeRole returned {Py.Repr(session2!.AssumedRoleUser.Arn)}");

        var stsHop2 = ctx.StsClient(credentials: session2!.Credentials);
        // Terminal assertion: an independent read (GetCallerIdentity, a different operation than
        // the AssumeRole that minted the session) at the destination -- not the mutating call's
        // own response -- confirms hop 2's Arn embeds ITS OWN session name, not hop 1's.
        var ident2 = await stsHop2.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(ident2.Arn == expectedArn2, $"expected {expectedArn2}, GetCallerIdentity on hop-2 session returned {Py.Repr(ident2.Arn)}");
        Ensure(
            !ident2.Arn.Contains(hop1SessionName, StringComparison.Ordinal),
            $"hop-1 session name {Py.Repr(hop1SessionName)} leaked into hop-2 identity {Py.Repr(ident2.Arn)}");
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

    private static async Task<string?> TryCreateRoleWithPrincipal(AmazonIdentityManagementServiceClient iam, string roleName, string trustDocJson, List<IamTag>? tags = null)
    {
        try
        {
            return (await iam.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = roleName,
                AssumeRolePolicyDocument = trustDocJson,
                Tags = tags ?? [],
            })).Role.Arn;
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

    private static List<IamTag>? ManagedTags()
    {
        return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-chainarn" }];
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
