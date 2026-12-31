// Translated from behavioral/sts/check_scoped_credentials_without_policy_or_duration_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.scoped-credentials-without-policy-or-duration-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedCredentialsWithoutPolicyOrDurationRejected
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedDurationSeconds = 0;

    private const string Check = "scoped-credentials-without-policy-or-duration-rejected";

    /// <summary>
    /// GetScopedCredentials with neither Policy nor DurationSeconds, or with DurationSeconds 0, is a
    /// ValidationError; DurationSeconds 1 alone issues credentials that add no scope-down layer. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_GetScopedCredentials.html
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-credentials-without-policy-or-duration-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var roleName = FidelityContext.UniqueName("sim2real-scope-req-");
        var trust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
        var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = trust,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;

        async Task GoneRole(string? name = null)
        {
            name ??= roleName;
            try
            {
                await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => GoneRole());

        var inline = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("sts:GetScopedCredentials", "sts:GetCallerIdentity"),
                ["Resource"] = "*",
            }),
        });
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = "required-members", PolicyDocument = inline });

        async Task GoneInline(string? name = null)
        {
            name ??= roleName;
            try
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "required-members" });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => GoneInline());

        var sessionName = FidelityContext.UniqueName("sim2real-req-");
        var assumed = await WhilePropagating(ctx, () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = arn, RoleSessionName = sessionName }));
        var parent = assumed.Credentials;
        // The SDK refuses DurationSeconds 0 itself; turn that off so the service answers.
        var caller = ctx.StsClient(credentials: parent);

        // Smallest legal duration on its own: issued, with no scope-down layer and inside the parent's life.
        var brief = await WhilePropagating(ctx, () => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { DurationSeconds = 1 }));
        Ensure(brief.ScopedPoliciesCount == 0, $"a duration-only issue counts {Py.Repr(brief.ScopedPoliciesCount)} layers");
        Ensure(
            At(brief.Credentials.Expiration) <= At(parent.Expiration),
            $"scoped expiration {Py.Repr(At(brief.Credentials.Expiration))} is past the session's {Py.Repr(At(parent.Expiration))}");
        Ensure(brief.SessionInfo.Arn == assumed.AssumedRoleUser.Arn, "SessionInfo.Arn changed");

        var got = await CodeAndMessage(() => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest()));
        var want = ("ValidationError", "At least one of the Policy or DurationSeconds parameters must be specified.");
        Ensure(got == want, $"a request with neither member gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        got = await CodeAndMessage(() => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { DurationSeconds = RefusedDurationSeconds }));
        want = ("ValidationError", "1 validation error detected: Value '0' at 'durationSeconds' failed to satisfy constraint: Member must have value greater than or equal to 1");
        Ensure(got == want, $"DurationSeconds 0 gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        // Restored: the same session issues again once a member is supplied.
        var restored = await caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { DurationSeconds = 900 });
        Ensure(restored.ScopedPoliciesCount == 0, $"ScopedPoliciesCount {Py.Repr(restored.ScopedPoliciesCount)}");
        Ensure(restored.Credentials.AccessKeyId != brief.Credentials.AccessKeyId, "two issues shared one key");
    }

    /// <summary>
    /// What the refusal of `call` says; a call that issues credentials fails the check.
    /// </summary>
    private static Task<(string Code, string Message)> CodeAndMessage(Func<Task<GetScopedCredentialsResponse>> call) =>
        IamFidelity.Error(call, answer => $"credentials were issued: ScopedPoliciesCount {Py.Repr(answer.ScopedPoliciesCount)}");

    /// <summary>
    /// Re-send `call` with backoff while a newly made role or inline grant answers AccessDenied.
    /// </summary>
    private static async Task<T> WhilePropagating<T>(FidelityContext ctx, Func<Task<T>> call, int attempts = 8)
    {
        var gap = 1.0;

        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                double? left = ctx.TimeLeftSeconds;
                left = left ?? 300.0;
                var outOfTries = attempt == attempts - 1 || left < gap + 45;

                if (exc.ErrorCode != "AccessDenied" || outOfTries)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(gap));
            gap = Math.Min(gap * 2, 16.0);
        }

        throw Fail("unreachable");
    }
}
