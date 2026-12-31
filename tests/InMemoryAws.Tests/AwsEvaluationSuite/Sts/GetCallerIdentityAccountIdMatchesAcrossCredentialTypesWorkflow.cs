// Translated from behavioral/sts/check_get_caller_identity_account_id_matches_across_credential_types_workflow.py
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

/// <summary>sts.get-caller-identity-account-id-matches-across-credential-types-workflow</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetCallerIdentityAccountIdMatchesAcrossCredentialTypesWorkflow
{
    private const string ManagedTagKey = "sim2real:managed";

    /// <summary>
    /// GetCallerIdentity reports the same Account whether the caller's credentials came from a plain IAM
    /// user, AssumeRole, GetSessionToken, or GetFederationToken, all minted from one IAM principal.
    /// </summary>
    [Test]
    [DisplayName("sts.get-caller-identity-account-id-matches-across-credential-types-workflow")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var userName = FidelityContext.UniqueName("sim2real-behav-xcred-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = ManagedTagKey, Value = "true" }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));
        var userArn = $"arn:aws:iam::{accountId}:user/{userName}";

        var roleName = FidelityContext.UniqueName("sim2real-behav-xcred-role-");
        JsonNode? roleTrust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = userArn },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = await CreateRoleWithNewPrincipal(iam, roleName, Dumps(roleTrust), tags: [new IamTag { Key = ManagedTagKey, Value = "true" }]);
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var policyName = "sim2real-behav-xcred-policy";
        JsonNode? userPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:GetFederationToken", "sts:GetSessionToken"),
                ["Resource"] = "*",
            }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = userName, PolicyName = policyName, PolicyDocument = Dumps(userPolicy) });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = policyName }));

        var accessKey = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = accessKey.AccessKeyId }));
        JsonNode? userCreds = new JsonObject { ["AccessKeyId"] = accessKey.AccessKeyId, ["SecretAccessKey"] = accessKey.SecretAccessKey };
        var baseClient = ctx.StsClient(credentials: SigningCredentials(userCreds!));
        await WaitForNewCredentials(baseClient);

        var baseline = await baseClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(baseline.Account == accountId, Py.Repr(baseline));
        var partition = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.Split(":").ToList()[1];
        userArn = $"arn:{partition}:iam::{accountId}:user/{userName}";
        Ensure(baseline.Arn == userArn, $"expected Arn {Py.Repr(userArn)} for the IAM user's own keys: {Py.Repr(baseline)}");

        var assumedCreds = await WaitForAssumeRole(baseClient, new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "xcred-assume" });
        var assumedIdentity = await ctx.StsClient(credentials: assumedCreds).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(assumedIdentity.Account == accountId, Py.Repr(assumedIdentity));
        var assumedArn = $"arn:{partition}:sts::{accountId}:assumed-role/{roleName}/xcred-assume";
        Ensure(assumedIdentity.Arn == assumedArn, $"expected Arn {Py.Repr(assumedArn)} for AssumeRole credentials: {Py.Repr(assumedIdentity)}");
        Ensure(
            assumedIdentity.UserId.EndsWith(":xcred-assume", StringComparison.Ordinal),
            $"expected UserId '<role id>:xcred-assume' for AssumeRole credentials: {Py.Repr(assumedIdentity)}");

        var fedName = Py.Head(FidelityContext.UniqueName("xcredfed-"), 32);
        var fedCreds = (await baseClient.GetFederationTokenAsync(new GetFederationTokenRequest { Name = fedName })).Credentials;
        var fedIdentity = await ctx.StsClient(credentials: fedCreds).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(fedIdentity.Account == accountId, Py.Repr(fedIdentity));
        var fedArn = $"arn:{partition}:sts::{accountId}:federated-user/{fedName}";
        Ensure(fedIdentity.Arn == fedArn, $"expected Arn {Py.Repr(fedArn)} for GetFederationToken credentials: {Py.Repr(fedIdentity)}");
        Ensure(
            fedIdentity.UserId == $"{accountId}:{fedName}",
            $"expected UserId {accountId}:{Py.Repr(fedName)} for GetFederationToken credentials: {Py.Repr(fedIdentity)}");

        var sessionCreds = (await baseClient.GetSessionTokenAsync(new GetSessionTokenRequest())).Credentials;
        var sessionIdentity = await ctx.StsClient(credentials: sessionCreds).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(sessionIdentity.Account == accountId, Py.Repr(sessionIdentity));
        Ensure(
            sessionIdentity.Arn == userArn,
            $"expected GetSessionToken credentials to keep the IAM user's Arn {Py.Repr(userArn)}: {Py.Repr(sessionIdentity)}");
        Ensure(
            sessionIdentity.UserId == baseline.UserId,
            $"expected GetSessionToken credentials to keep the IAM user's UserId {Py.Repr(baseline.UserId)}: {Py.Repr(sessionIdentity)}");
    }

    /// <summary>
    /// Create a role trusting a just-created principal, polling past the transient MalformedPolicyDocument
    /// ("Invalid principal in policy") while that principal propagates.
    /// </summary>
    private static async Task<string> CreateRoleWithNewPrincipal(AmazonIdentityManagementServiceClient iamClient, string roleName, string trustPolicyJson, List<IamTag>? tags = null, double timeoutS = 20.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastErr = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                var kwargs = new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = trustPolicyJson };

                if (tags?.Count > 0)
                {
                    kwargs.Tags = tags;
                }

                return (await iamClient.CreateRoleAsync(kwargs)).Role.Arn;
            }
            catch (AmazonServiceException err)
            {
                if (err.ErrorCode != "MalformedPolicyDocument")
                {
                    throw;
                }

                lastErr = err;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"create_role never accepted the new principal within {timeoutS}s: {lastErr?.Message}");
    }

    private static async Task WaitForNewCredentials(AmazonSecurityTokenServiceClient stsClient, double timeoutS = 30.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastErr = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await stsClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return;
            }
            catch (AmazonServiceException err)
            {
                var code = err.ErrorCode;

                if (code is not ("InvalidClientTokenId" or "AccessDenied"))
                {
                    throw;
                }

                lastErr = err;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"new access key never became active within {timeoutS}s: {lastErr?.Message}");
    }

    private static async Task<Credentials> WaitForAssumeRole(AmazonSecurityTokenServiceClient stsClient, AssumeRoleRequest kwargs, double timeoutS = 30.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastErr = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return (await stsClient.AssumeRoleAsync(kwargs)).Credentials;
            }
            catch (AmazonServiceException err)
            {
                if (err.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                lastErr = err;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"assume_role never became permitted within {timeoutS}s: {lastErr?.Message}");
    }
}
