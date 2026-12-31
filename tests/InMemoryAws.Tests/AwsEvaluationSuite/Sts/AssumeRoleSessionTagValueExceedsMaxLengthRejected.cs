// Translated from behavioral/sts/check_assume_role_session_tag_value_exceeds_max_length_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-session-tag-value-exceeds-max-length-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionTagValueExceedsMaxLengthRejected
{
    /// <summary>
    /// AssumeRole accepts a session tag value of exactly 256 characters and rejects 257 with
    /// ValidationError and the exact length-constraint message, on every retry.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-tag-value-exceeds-max-length-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var stsAdmin = ctx.Sts;
        var accountId = (await stsAdmin.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var roleName = FidelityContext.UniqueName("sim2real-tagmax-role-");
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
        ctx.OnCleanup(() => DeleteRoleIfExists(iam, roleName));

        // botocore enforces the 256-char limit client-side; disable local validation so the
        // over-length value actually reaches the service.
        var sts = ctx.Sts;

        List<StsTag> maxLenTags = [new StsTag { Key = "Team", Value = new string('v', 256) }];
        List<StsTag> overLenTags = [new StsTag { Key = "Team", Value = new string('v', 257) }];
        var overLenMessage = $"1 validation error detected: Value '{new string('v', 257)}' at 'tags.1.member.value' failed to satisfy constraint: Member must have length less than or equal to 256";

        // IAM trust propagation can lag a few seconds after CreateRole.
        var control = await PollUntil(
            () => TryAssume(sts, roleArn, "sim2real-tagmax-ctrl", maxLenTags),
            r => r is not null,
            timeoutS: 30.0,
            intervalS: 2.0);
        Ensure(control!.Credentials is not null, "'Credentials' in control");

        var (code, message) = await Error(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "sim2real-tagmax-over",
            Tags = overLenTags,
        }));
        Ensure(code == "ValidationError", $"expected ValidationError, got {Py.Repr(code)}");
        Ensure(message == overLenMessage, message);

        var (codeAgain, messageAgain) = await Error(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "sim2real-tagmax-over2",
            Tags = overLenTags,
        }));
        Ensure(codeAgain == "ValidationError", codeAgain);
        Ensure(messageAgain == overLenMessage, messageAgain);

        var control2 = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "sim2real-tagmax-ctrl2",
            Tags = maxLenTags,
        });
        Ensure(control2.Credentials is not null, "'Credentials' in control_2");

        // The minted credentials must be a usable identity, not just a response shape.
        var creds = control2.Credentials;
        var sessionSts = ctx.StsClient(credentials: creds);
        var identity = await sessionSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var expectedArnSuffix = $":assumed-role/{roleName}/sim2real-tagmax-ctrl2";
        Ensure(
            identity.Account == accountId,
            $"expected the assumed session to resolve to account {Py.Repr(accountId)}, got {Py.Repr(identity.Account)}");
        Ensure(
            identity.Arn.EndsWith(expectedArnSuffix, StringComparison.Ordinal),
            $"expected the assumed session's identity ARN to end with {Py.Repr(expectedArnSuffix)}, got {Py.Repr(identity.Arn)}");
    }

    private static async Task<AssumeRoleResponse?> TryAssume(AmazonSecurityTokenServiceClient stsClient, string roleArn, string sessionName, List<StsTag> tags)
    {
        try
        {
            return await stsClient.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName, Tags = tags });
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
    /// `(code, message)` of the refusal `fn()` raises; raises if the call succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");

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
