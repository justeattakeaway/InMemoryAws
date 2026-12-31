// Translated from behavioral/iam__sts/check_assume_role_minimum_session_token_size_pads_the_issued_token.py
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

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamSts;

/// <summary>iam__sts.assume-role-minimum-session-token-size-pads-the-issued-token</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleMinimumSessionTokenSizePadsTheIssuedToken
{
    private const string Check = "assume-role-minimum-session-token-size-pads-the-issued-token";

    /// <summary>
    /// A MinimumSessionTokenSize of 2048 on AssumeRole pads a smaller session token to exactly 2048 bytes
    /// with SessionTokenUtilization 50 (of the 4096-byte maximum), and the padded token still authenticates
    /// as the assumed role. Reference:
    /// https://docs.aws.amazon.com/sdk-for-kotlin/api/latest/sts/aws.sdk.kotlin.services.sts.model/-assume-role-request/minimum-session-token-size.html
    /// </summary>
    [Test]
    [DisplayName("iam__sts.assume-role-minimum-session-token-size-pads-the-issued-token")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var roleArn = await AssumableRole(ctx, iam, sts);

        var bare = await AssumeOncePropagated(
            sts,
            new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = FidelityContext.UniqueName("sim2real-bare-") });
        var bareSize = bare.SessionTokenSize!.Value;
        Ensure(
            bareSize < 2048,
            $"a token issued with no MinimumSessionTokenSize is expected below the 2048-byte floor this check requests, got SessionTokenSize={Py.Repr(bareSize)}");

        var floored = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-floored-"),
            MinimumSessionTokenSize = 2048,
        });
        var flooredCreds = floored.Credentials;
        // Padding fills the token to exactly the requested floor; 2048 of the 4096-byte maximum is 50%.
        var got = (floored.SessionTokenSize!.Value, floored.SessionTokenUtilization!.Value);
        Ensure(
            got == (2048, 50),
            $"a MinimumSessionTokenSize=2048 request must pad the token to exactly 2048 bytes at SessionTokenUtilization 50, got (SessionTokenSize, SessionTokenUtilization)={Py.Repr(got)}");

        var assumedClient = ctx.StsClient(credentials: flooredCreds);
        var identity = await assumedClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            identity.Arn == floored.AssumedRoleUser.Arn,
            $"the padded token must authenticate as the role it was issued for: {Py.Repr(identity.Arn)} != {Py.Repr(floored.AssumedRoleUser.Arn)}");
    }

    private static async Task<string> AssumableRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, AmazonSecurityTokenServiceClient sts)
    {
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var roleName = FidelityContext.UniqueName("sim2real-behav-mintoksize-");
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
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));
        return roleArn;
    }

    /// <summary>
    /// `assume_role(**kwargs)`, retried while the fresh trust policy has not yet propagated.
    /// </summary>
    private static async Task<AssumeRoleResponse> AssumeOncePropagated(AmazonSecurityTokenServiceClient sts, AssumeRoleRequest kwargs)
    {
        var deadline = FidelityTime.Monotonic() + 30.0;
        string? lastCode = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return await sts.AssumeRoleAsync(kwargs);
            }
            catch (AmazonServiceException exc)
            {
                lastCode = exc.ErrorCode;

                if (lastCode != "AccessDenied")
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
            }
        }

        throw Fail($"assume_role never became permitted within 30s; last code {Py.Repr(lastCode)}");
    }
}
