// Translated from behavioral/sts/check_chained_session_tag_redefining_an_inherited_transitive_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.chained-session-tag-redefining-an-inherited-transitive-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ChainedSessionTagRedefiningAnInheritedTransitiveKeyRejected
{
    private static readonly List<IamTag> Mark = [new IamTag { Key = "sim2real", Value = "chained-transitive-redefine" }];
    private const string Clash = "One of the specified transitive tag keys can't be set because it conflicts with a transitive tag key from the calling session.";
    // What a new role, or the first call on freshly vended credentials, answers until it propagates.
    private static readonly (string, string) Warming = ("AccessDenied", "InvalidClientTokenId");

    /// <summary>
    /// In a role chain, a session tag whose key an inherited transitive tag already holds is refused, in
    /// either letter case, while a new key and an untagged hop are accepted.
    /// </summary>
    [Test]
    [DisplayName("sts.chained-session-tag-redefining-an-inherited-transitive-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var trust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
            }),
        });

        var first = FidelityContext.UniqueName("sim2real-trc1-");
        var second = FidelityContext.UniqueName("sim2real-trc2-");
        var secondArn = $"arn:aws:iam::{ctx.Account}:role/{second}";

        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = second, AssumeRolePolicyDocument = trust, Tags = Mark });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = second }), "NoSuchEntity"));

        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = first, AssumeRolePolicyDocument = trust, Tags = Mark });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = first }), "NoSuchEntity"));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = first,
            PolicyName = "chain-onward",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
                    ["Resource"] = secondArn,
                }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = first, PolicyName = "chain-onward" }),
            "NoSuchEntity"));

        var hop1 = await UntilGranted(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = $"arn:aws:iam::{ctx.Account}:role/{first}",
                RoleSessionName = "hop-one",
                Tags = [new StsTag { Key = "Project", Value = "alpha" }, new StsTag { Key = "Stage", Value = "one" }],
                TransitiveTagKeys = ["Project"],
            }),
            "the first role never became assumable with session tags");
        var creds = hop1.Credentials;
        var chained = ctx.StsClient(credentials: creds);

        // Positive control: the chained hop with a key no transitive tag holds is accepted.
        var fresh = await UntilGranted(
            () => chained.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = secondArn,
                RoleSessionName = "hop-two-fresh",
                Tags = [new StsTag { Key = "Stage", Value = "two" }],
            }),
            "the chained hop with a non-inherited key was refused");
        var freshArn = fresh.AssumedRoleUser.Arn;
        Ensure(
            freshArn.EndsWith($":assumed-role/{second}/hop-two-fresh", StringComparison.Ordinal),
            $"the accepted chained session has ARN suffix {Py.Repr(Py.RSplit(freshArn, ":", 1)[^1])}");

        foreach (var key in new[] { "Project", "PROJECT" })
        {
            var got = await Refusal(() => chained.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = secondArn,
                RoleSessionName = "hop-two-clash",
                Tags = [new StsTag { Key = key, Value = "beta" }],
            }));
            Ensure(
                got == ("InvalidParameterValue", Clash),
                $"a session tag {Py.Repr(key)} redefining the inherited transitive key gave {Py.Repr(got)}");
        }

        // The untagged hop is accepted again after the refusals: nothing in the chain was spoiled.
        var plain = await chained.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = secondArn, RoleSessionName = "hop-two-plain" });
        Ensure(
            plain.AssumedRoleUser.Arn.EndsWith($":assumed-role/{second}/hop-two-plain", StringComparison.Ordinal),
            $"the untagged chained session has ARN suffix {Py.Repr(Py.RSplit(plain.AssumedRoleUser.Arn, ":", 1)[^1])}");
    }

    /// <summary>
    /// (code, message) of the ClientError `fn` raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call succeeded: {Py.Repr(result)}");

    /// <summary>
    /// Retry `fn` on AccessDenied while a new role or policy reaches STS; at most 10 tries.
    /// </summary>
    private static async Task<T> UntilGranted<T>(Func<Task<T>> fn, string what)
    {
        var delay = 1.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (!new[] { Warming.Item1, Warming.Item2 }.Contains(exc.ErrorCode) || attempt == 9)
                {
                    throw;
                }
            }

            // IAM exposes no read reporting when a new role is assumable; back off and retry.
            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }

        throw Fail($"{what}: never granted");
    }
}
