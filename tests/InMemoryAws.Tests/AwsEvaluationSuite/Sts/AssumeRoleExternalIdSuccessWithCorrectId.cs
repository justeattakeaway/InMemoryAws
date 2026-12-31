// Translated from behavioral/sts/check_assume_role_external_id_success_with_correct_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-external-id-success-with-correct-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleExternalIdSuccessWithCorrectId
{
    /// <summary>
    /// AssumeRole with the ExternalId the trust policy requires issues ASIA credentials, and
    /// GetCallerIdentity through them returns the assumed-role ARN and RoleId:session UserId.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-external-id-success-with-correct-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;
        var iam = ctx.Iam;

        async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, int timeoutS = 60, double intervalS = 2.0, string description = "condition")
        {
            var deadline = FidelityTime.Monotonic() + timeoutS;

            while (true)
            {
                var last = await probe();

                if (predicate(last))
                {
                    return last;
                }

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw Fail($"{description} not met within {timeoutS}s. Last result: {Py.Repr(last)}");
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        async Task DropRole(string roleName)
        {
            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }

        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var expectedExternalId = FidelityContext.UniqueName("sim2real-behav-extid-");
        var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = "sts:AssumeRole",
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["sts:ExternalId"] = expectedExternalId } },
            }),
        };
        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Tags = [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }],
        })).Role;
        ctx.OnCleanup(() => DropRole(roleName));
        var roleArn = created.Arn;
        var roleId = created.RoleId;

        var sessionName = FidelityContext.UniqueName("sim2real-behav-sess-");

        async Task<AssumeRoleResponse?> TryAssume()
        {
            try
            {
                return await sts.AssumeRoleAsync(new AssumeRoleRequest
                {
                    RoleArn = roleArn,
                    RoleSessionName = sessionName,
                    ExternalId = expectedExternalId,
                });
            }
            catch (AmazonServiceException)
            {
                return null;
            }
        }

        // IAM trust-policy propagation lags CreateRole by seconds; poll the identical call.
        var resp = await PollUntil(
            TryAssume,
            r => r is not null,
            timeoutS: 120,
            intervalS: 3.0,
            description: $"role {roleArn} became assumable with the correct ExternalId");

        var aru = resp!.AssumedRoleUser;
        var expectedArn = $"arn:aws:sts::{accountId}:assumed-role/{roleName}/{sessionName}";
        var expectedUid = $"{roleId}:{sessionName}";
        Ensure(aru.Arn == expectedArn, $"AssumedRoleUser.Arn: expected {Py.Repr(expectedArn)}, got {Py.Repr(aru.Arn)}");
        Ensure(aru.AssumedRoleId == expectedUid, $"AssumedRoleUser.AssumedRoleId: expected {Py.Repr(expectedUid)}, got {Py.Repr(aru.AssumedRoleId)}");

        var creds = resp!.Credentials;
        Ensure(
            creds.AccessKeyId.StartsWith("ASIA", StringComparison.Ordinal),
            $"temporary AssumeRole access key id must be in the ASIA class; got {Py.Repr(Py.Head(creds.AccessKeyId, 4))}");
        Ensure(
            creds.SecretAccessKey is not null && !string.IsNullOrEmpty(creds.SecretAccessKey),
            "AssumeRole must return a non-empty SecretAccessKey");
        Ensure(creds.SessionToken is not null && !string.IsNullOrEmpty(creds.SessionToken), "AssumeRole must return a non-empty SessionToken");

        var derived = ctx.StsClient(credentials: creds);

        async Task<GetCallerIdentityResponse?> IdentityOrNone()
        {
            try
            {
                return await derived.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            }
            catch (AmazonServiceException)
            {
                return null;
            }
        }

        var identity = await PollUntil(
            IdentityOrNone,
            r => r is not null,
            timeoutS: 120,
            intervalS: 2.0,
            description: "GetCallerIdentity through the assumed-role credentials succeeded");

        Ensure(identity!.Account == accountId, Py.Repr((identity!.Account, accountId)));
        Ensure(
            identity!.Arn == expectedArn,
            $"GetCallerIdentity in the assumed-role session must return the sts assumed-role ARN {Py.Repr(expectedArn)}, not the iam role ARN; got {Py.Repr(identity!.Arn)}");
        Ensure(identity!.Arn != roleArn, $"GetCallerIdentity must not echo the role's iam ARN back as the caller identity: {Py.Repr(identity!.Arn)}");
        Ensure(identity!.UserId == expectedUid, $"GetCallerIdentity.UserId: expected {Py.Repr(expectedUid)}, got {Py.Repr(identity!.UserId)}");
    }
}
