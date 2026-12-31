// Translated from behavioral/sts/check_assume_role_session_tag_keys_differing_only_in_case_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-session-tag-keys-differing-only-in-case-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionTagKeysDifferingOnlyInCaseRejected
{
    private static readonly List<IamTag> Label = [new IamTag { Key = "sim2real", Value = "case-folded-session-tag-keys" }];
    private const string CaseClash = "Duplicate tag keys found. Please note that Tag keys are case insensitive.";
    // A role IAM has just written, or keys STS has just minted, answer these until they propagate.
    private static readonly (string, string) NotYet = ("AccessDenied", "InvalidClientTokenId");

    /// <summary>
    /// AssumeRole refuses session tags Department and department together, since tag keys are case
    /// insensitive, while distinct keys are accepted and usable and the lower-case key alone is accepted
    /// under the session name requested. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_AssumeRole.html Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_session-tags.html
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-tag-keys-differing-only-in-case-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var role = FidelityContext.UniqueName("sim2real-stcase-");
        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            Tags = Label,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
                }),
            }),
        })).Role;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        var roleArn = created.Arn;
        Ensure(
            Py.FullMatch($@"arn:[^:]+:iam::{ctx.Account}:role/{Regex.Escape(role)}", roleArn).Success,
            $"CreateRole returned an ARN of unexpected shape for the new role: {Py.Repr(roleArn)}");
        var partition = roleArn.Split(":").ToList()[1];

        // Positive control: two keys that differ in more than case are both taken.
        var distinct = await OncePropagated(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = "distinct-keys",
                Tags = [new StsTag { Key = "Department", Value = "Marketing" }, new StsTag { Key = "Division", Value = "Retail" }],
            }),
            "the role never became assumable with session tags");
        var sessionArn = distinct.AssumedRoleUser.Arn;
        var expectedSession = $"arn:{partition}:sts::{ctx.Account}:assumed-role/{role}/distinct-keys";
        Ensure(sessionArn == expectedSession, $"the tagged session ARN is {Py.Repr(sessionArn)}, expected the role's distinct-keys session");
        var creds = distinct.Credentials;
        var asSession = ctx.StsClient(credentials: creds);
        string who = (await OncePropagated(() => asSession.GetCallerIdentityAsync(new GetCallerIdentityRequest()), "the tagged session's keys")).Arn;
        Ensure(who == expectedSession, $"the tagged session's credentials resolve to {Py.Repr(who)}, not to the session AssumeRole named");

        // The one break: the second key repeats the first in other letter case.
        var got = await SettledRefusal(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "case-only-keys",
            Tags = [new StsTag { Key = "Department", Value = "Marketing" }, new StsTag { Key = "department", Value = "Engineering" }],
        }));
        Ensure(got == ("InvalidParameterValue", CaseClash), $"session tags Department and department together gave {Py.Repr(got)}");

        // The lower-case spelling on its own is a legal neighbour and is accepted after the refusal.
        var lower = await OncePropagated(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = "lower-key-only",
                Tags = [new StsTag { Key = "department", Value = "Engineering" }],
            }),
            "the single lower-case tag request");
        var lowerArn = lower.AssumedRoleUser.Arn;
        Ensure(
            lowerArn == $"arn:{partition}:sts::{ctx.Account}:assumed-role/{role}/lower-key-only",
            $"the single lower-case tag session has ARN suffix {Py.Repr(Py.RSplit(lowerArn, ":", 1)[^1])}");
    }

    /// <summary>
    /// `call()`, retried with backoff while a new role is still unknown to STS (10 tries).
    /// </summary>
    private static async Task<T> OncePropagated<T>(Func<Task<T>> call, string what)
    {
        var pause = 1.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                if (!new[] { NotYet.Item1, NotYet.Item2 }.Contains(exc.ErrorCode) || attempt == 9)
                {
                    throw;
                }
            }

            // Nothing reports a role becoming assumable, so back off and ask again.
            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 8.0);
        }

        throw Fail($"{what}: still not propagated");
    }

    /// <summary>
    /// (code, message) `call()` is refused with; an accepted call fails the check.
    /// </summary>
    private static Task<(string Code, string Message)> RefusalOf<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, answer => $"AssumeRole accepted the request and returned {Py.Repr(answer)}; a refusal was expected");

    /// <summary>
    /// `_refusal_of(call)`, asked again with backoff while the refusal is still propagation.
    /// </summary>
    private static async Task<(string, string)> SettledRefusal<T>(Func<Task<T>> call)
    {
        var pause = 1.0;
        var got = await RefusalOf(call);

        foreach (var _ in Enumerable.Range(0, 9))
        {
            if (!new[] { NotYet.Item1, NotYet.Item2 }.Contains(got.Item1))
            {
                return got;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 8.0);
            got = await RefusalOf(call);
        }

        return got;
    }
}
