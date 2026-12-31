// Translated from behavioral/sts/check_assume_role_session_tag_key_with_reserved_aws_prefix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-session-tag-key-with-reserved-aws-prefix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionTagKeyWithReservedAwsPrefixRejected
{
    private const string Check = "assume-role-session-tag-key-with-reserved-aws-prefix-rejected";

    private const string ReservedMessage = "Tag keys beginning with aws: are reserved for system use.";

    /// <summary>
    /// A session tag key beginning with aws: is reserved and AssumeRole refuses it, though the key pattern
    /// admits a colon; the same key without the reserved prefix is accepted. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_tags.html
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-tag-key-with-reserved-aws-prefix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var roleName = FidelityContext.UniqueName("sim2real-tagpfx-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
            }),
        };
        var role = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));
        var roleArn = role.Arn;

        var accepted = await AssumeWhenTrusted(
            sts,
            new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = "sim2real-tagpfx-ok",
                Tags = [new StsTag { Key = "app:team", Value = "blue" }],
            });
        Ensure(
            accepted.AssumedRoleUser.Arn.EndsWith($":assumed-role/{roleName}/sim2real-tagpfx-ok", StringComparison.Ordinal),
            $"the control session's ARN {Py.Repr(accepted.AssumedRoleUser.Arn)} names another session");

        var got = await Refusal(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "sim2real-tagpfx-bad",
            Tags = [new StsTag { Key = "aws:team", Value = "blue" }],
        }));
        Ensure(
            got == ("InvalidParameterValue", ReservedMessage),
            $"session tag key aws:team gave {Py.Repr(got)}, expected InvalidParameterValue with {Py.Repr(ReservedMessage)}");
    }

    /// <summary>
    /// (code, message) of the refusal `fn` raises; an unexpected success raises instead.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"the call was expected to be refused; it returned {Py.Repr(result)}");

    /// <summary>
    /// AssumeRole, waiting out the AccessDenied a just-created role answers until it propagates.
    /// </summary>
    private static async Task<AssumeRoleResponse> AssumeWhenTrusted(AmazonSecurityTokenServiceClient sts, AssumeRoleRequest kwargs)
    {
        var delay = 1.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await sts.AssumeRoleAsync(kwargs);
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || attempt == 9)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }

        throw Fail("unreachable");
    }
}
