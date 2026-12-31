// Translated from behavioral/sts/check_assume_role_external_id_mismatch_rejected.py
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

/// <summary>sts.assume-role-external-id-mismatch-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleExternalIdMismatchRejected
{
    /// <summary>
    /// A trust policy requiring sts:ExternalId refuses AssumeRole with a wrong or missing ExternalId as
    /// AccessDenied, while the correct ExternalId yields usable assumed-role credentials.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-external-id-mismatch-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var correctExternalId = FidelityContext.UniqueName("sim2real-extid-correct-");
        var roleName = FidelityContext.UniqueName("sim2real-extid-role-");
        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = "sts:AssumeRole",
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["sts:ExternalId"] = correctExternalId } },
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(trustPolicy) })).Role.Arn;
        ctx.OnCleanup(() => DeleteRoleIfExists(iam, roleName));

        // IAM trust propagation can lag a few seconds after CreateRole, so poll.
        var control = await PollUntil(
            () => TryAssume(sts, roleArn, "sim2real-extid-ctrl", correctExternalId),
            r => r is not null,
            timeoutS: 30.0,
            intervalS: 2.0);
        Ensure(control!.Credentials is not null, $"expected Credentials in AssumeRole response, got {Py.Repr(control)}");
        await AssertUsableAssumedRoleIdentity(ctx, control!.Credentials, accountId, roleName, "sim2real-extid-ctrl");

        var callerArn = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var denied = $"User: {callerArn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}";

        var (code, message) = await Refusal(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "sim2real-extid-wrong",
            ExternalId = "definitely-not-the-right-one",
        }));
        Ensure(code == "AccessDenied", $"expected AccessDenied, got {Py.Repr(code)}");
        Ensure(message == denied, message);

        var (codeAgain, messageAgain) = await Refusal(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "sim2real-extid-wrong2",
            ExternalId = "definitely-not-the-right-one",
        }));
        Ensure(codeAgain == "AccessDenied", $"expected AccessDenied, got {Py.Repr(codeAgain)}");
        Ensure(messageAgain == denied, messageAgain);

        var (codeMissing, messageMissing) = await Refusal(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "sim2real-extid-missing",
        }));
        Ensure(codeMissing == "AccessDenied", $"expected AccessDenied, got {Py.Repr(codeMissing)}");
        Ensure(messageMissing == denied, messageMissing);

        var control2 = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "sim2real-extid-ctrl2",
            ExternalId = correctExternalId,
        });
        Ensure(control2.Credentials is not null, $"expected Credentials in AssumeRole response, got {Py.Repr(control2)}");
        await AssertUsableAssumedRoleIdentity(ctx, control2.Credentials, accountId, roleName, "sim2real-extid-ctrl2");
    }

    /// <summary>
    /// Require GetCallerIdentity through the credentials to return this role/session's ARN.
    /// </summary>
    private static async Task AssertUsableAssumedRoleIdentity(FidelityContext ctx, Credentials credentials, string accountId, string roleName, string sessionName)
    {
        var assumedClient = ctx.StsClient(credentials: credentials);
        // Freshly issued credentials can briefly fail InvalidClientTokenId; poll.
        async Task<GetCallerIdentityResponse?> TryGetCallerIdentity()
        {
            try
            {
                return await assumedClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode == "InvalidClientTokenId")
                {
                    return null;
                }

                throw;
            }
        }

        var identity = await PollUntil(TryGetCallerIdentity, r => r is not null, timeoutS: 15.0, intervalS: 2.0);
        var expectedArn = $"arn:aws:sts::{accountId}:assumed-role/{Py.Str(roleName)}/{Py.Str(sessionName)}";
        Ensure(identity!.Arn == expectedArn, $"expected assumed-role identity {Py.Repr(expectedArn)}, got {Py.Repr(identity!.Arn)}");
        Ensure(identity!.Account == accountId, $"expected account {Py.Repr(accountId)}, got {Py.Repr(identity!.Account)}");
    }

    private static async Task<AssumeRoleResponse?> TryAssume(AmazonSecurityTokenServiceClient stsClient, string roleArn, string sessionName, string externalId)
    {
        try
        {
            return await stsClient.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = sessionName,
                ExternalId = externalId,
            });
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
