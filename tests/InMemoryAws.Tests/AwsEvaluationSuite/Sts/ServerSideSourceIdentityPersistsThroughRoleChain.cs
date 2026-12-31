// Translated from behavioral/sts/check_server_side_source_identity_persists_through_role_chain.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.server-side-source-identity-persists-through-role-chain</summary>
[Category("AwsEvaluationSuite")]
public sealed class ServerSideSourceIdentityPersistsThroughRoleChain
{
    /// <summary>
    /// aws:SourceIdentity set on the first AssumeRole of a chain is carried unchanged onto a second,
    /// chained AssumeRole call even though the second hop never re-specifies it -- the value is
    /// enforced/propagated server-side, not supplied by the client at later hops.
    /// </summary>
    [Test]
    [DisplayName("sts.server-side-source-identity-persists-through-role-chain")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var roleAName = FidelityContext.UniqueName("sim2real-srcid-a-");
        var roleBName = FidelityContext.UniqueName("sim2real-srcid-b-");

        // Trust root A: any principal in this account may assume it and set a source identity
        // (the calling test identity already has sts:AssumeRole via its own permissions policy).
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
        var roleAArn = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleAName, AssumeRolePolicyDocument = Dumps(trustA) })).Role.Arn;
        ctx.OnCleanup(() => DeleteRole(iam, roleAName));

        // Role A needs its own permission to assume + carry source identity into role B.
        JsonNode? permA = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:SetSourceIdentity"),
                ["Resource"] = $"arn:aws:iam::{accountId}:role/{roleBName}",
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
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:SetSourceIdentity"),
            }),
        };
        // A trust policy that names a just-created role as Principal can transiently be rejected
        // ("Invalid principal in policy") until IAM control-plane propagation completes. Retry.
        var roleBArn = await PollUntil(
            () => TryCreateRoleWithPrincipal(iam, roleBName, Dumps(trustB)),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        ctx.OnCleanup(() => DeleteRole(iam, roleBName));

        var sourceIdentity = FidelityContext.UniqueName("alice-");

        var session1 = await PollUntil(
            () => TryAssume(sts, roleAArn, FidelityContext.UniqueName("hop1-"), new AssumeRoleRequest { SourceIdentity = sourceIdentity }),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        Ensure(
            session1!.SourceIdentity == sourceIdentity,
            $"AssumeRole must echo the SourceIdentity it was given on hop 1; expected {Py.Repr(sourceIdentity)}, got {Py.Repr(session1?.SourceIdentity)}");
        var stsHop1 = ctx.StsClient(credentials: session1!.Credentials);

        // Second hop: chain into role B WITHOUT re-specifying SourceIdentity at all.
        var session2 = await PollUntil(
            () => TryAssume(stsHop1, roleBArn!, FidelityContext.UniqueName("hop2-"), new AssumeRoleRequest()),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        Ensure(session2!.SourceIdentity == sourceIdentity, "SourceIdentity must persist unchanged through a role chain without being resupplied");

        // GetCallerIdentity on the hop-2 session confirms it is genuinely role B's session.
        var stsHop2 = ctx.StsClient(credentials: session2!.Credentials);
        // Fresh session credentials can be refused with InvalidClientTokenId until they propagate.
        var ident2 = await PollUntil(() => TryCallerIdentity(stsHop2), r => r is not null, timeoutS: 60, intervalS: 2);
        var expectedPrefix = $"arn:aws:sts::{accountId}:assumed-role/{roleBName}/";
        Ensure(
            ident2!.Arn.StartsWith(expectedPrefix, StringComparison.Ordinal),
            $"hop-2 GetCallerIdentity must be an assumed-role session for role B; expected an Arn starting with {Py.Repr(expectedPrefix)}, got {Py.Repr(ident2!.Arn)}");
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

    private static async Task<string?> TryCreateRoleWithPrincipal(AmazonIdentityManagementServiceClient iam, string roleName, string trustDocJson)
    {
        try
        {
            return (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = trustDocJson })).Role.Arn;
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

    private static async Task<GetCallerIdentityResponse?> TryCallerIdentity(AmazonSecurityTokenServiceClient stsClient)
    {
        try
        {
            return await stsClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode == "InvalidClientTokenId")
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
