// Translated from behavioral/sts/check_e2e_assume_role_oversized_session_policy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
#pragma warning disable CS0618 // The check reads PackedPolicySize, which the SDK marks obsolete.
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

/// <summary>sts.e2e-assume-role-oversized-session-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class E2eAssumeRoleOversizedSessionPolicyRejected
{
    /// <summary>
    /// AssumeRole rejects oversized session Tags with PackedPolicyTooLarge and the exact message, while
    /// small tags on the same role succeed before and after, minting credentials that GetCallerIdentity
    /// resolves to the assumed-role ARN.
    /// </summary>
    [Test]
    [DisplayName("sts.e2e-assume-role-oversized-session-policy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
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
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(trustPolicy) })).Role.Arn;
        ctx.OnCleanup(() => DeleteRoleIfExists(iam, roleName));

        List<StsTag> smallTags = [new StsTag { Key = "Team", Value = "engineering" }];

        // IAM trust policies are eventually consistent; poll until the role is assumable at all,
        // using the small control tag set first so a transient AccessDenied doesn't get misread.
        var controlResp = await PollUntil(
            () => TryAssume(sts, roleArn, FidelityContext.UniqueName("sess-ctrl-"), new AssumeRoleRequest { Tags = smallTags }),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        Ensure(
            controlResp!.Credentials is not null,
            $"AssumeRole with the small control tag set must issue credentials once the trust policy has propagated; got response keys {Py.Repr(controlResp)}");
        Ensure(
            controlResp!.PackedPolicySize!.Value < 100,
            $"a small session tag set must pack well under the 100% quota; got {controlResp!.PackedPolicySize!.Value}");

        // An oversized inline Policy hits its own 2048-char ValidationError first, so session Tags
        // (50 tags, each within its own key/value limits) are used to exceed the packed size.
        var oversizedTags = Enumerable.Range(0, 50).Select(i => new StsTag
        {
            Key = $"T{i:D3}" + (new string('k', 120)),
            Value = new string('v', 256),
        }).ToList();
        var (code, message) = await ClientError(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sess-big-"),
            Tags = oversizedTags,
        }));
        Ensure(code == "PackedPolicyTooLarge", code);
        Ensure(
            message == "Serialized token too large for session. Token size of 26092 bytes exceeds the maximum allowed limit of 4096 bytes.",
            message);

        // Repeated control: the rejection is specific to the oversized tags.
        var sessionName2 = FidelityContext.UniqueName("sess-ctrl2-");
        var controlResp2 = await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName2, Tags = smallTags });
        Ensure(
            controlResp2.Credentials is not null,
            $"AssumeRole with a small tag set on the same role must still issue credentials after the oversized-tags rejection above; got response keys {Py.Repr(controlResp2)}");

        // The minted credentials must actually authenticate, not merely be present in the response.
        var minted = controlResp2.Credentials;
        var mintedSts = ctx.StsClient(credentials: minted);
        var identity = await mintedSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var expectedArn = $"arn:aws:sts::{accountId}:assumed-role/{roleName}/{sessionName2}";
        Ensure(
            identity.Arn == expectedArn,
            $"minted credentials from the post-rejection positive control must be live and identify as {Py.Repr(expectedArn)} via an independent GetCallerIdentity call; got {Py.Repr(identity.Arn)}");
    }

    /// <summary>
    /// The (code, message) of the ClientError `fn` raises; an unexpected success fails loudly.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError(Func<Task> fn) =>
        IamFidelity.Error(fn, "the call succeeded where AWS refuses it");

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

    private static async Task DeleteRoleIfExists(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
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
