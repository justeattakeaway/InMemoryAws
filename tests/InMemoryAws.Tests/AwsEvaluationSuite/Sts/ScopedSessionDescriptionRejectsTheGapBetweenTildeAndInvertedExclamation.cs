// Translated from behavioral/sts/check_scoped_session_description_rejects_the_gap_between_tilde_and_inverted_exclamation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.scoped-session-description-rejects-the-gap-between-tilde-and-inverted-exclamation</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedSessionDescriptionRejectsTheGapBetweenTildeAndInvertedExclamation
{
    private const string Check = "scoped-session-description-rejects-the-gap-between-tilde-and-inverted-exclamation";

    private const string DescriptionPattern = "[\\u0009\\u000A\\u000D\\u0020-\\u007E\\u00A1-\\u00FF]*";
    private static readonly string Narrow = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" }),
    });

    /// <summary>
    /// GetScopedCredentials refuses a ScopedSessionDescription holding U+007F or U+00A0, which its pattern
    /// skips, as a ValidationError, and issues credentials for U+007E and U+00A1 in that place. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_GetScopedCredentials.html
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-session-description-rejects-the-gap-between-tilde-and-inverted-exclamation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var roleName = FidelityContext.UniqueName("sim2real-scope-desc-");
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
        var role = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = trust,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;

        async Task DeleteRole(string? name = null)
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

        ctx.OnCleanup(() => DeleteRole());

        var permissions = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("sts:GetScopedCredentials", "sts:GetCallerIdentity"),
                ["Resource"] = "*",
            }),
        });
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = "describe-scoped", PolicyDocument = permissions });

        async Task DeletePermissions(string? name = null)
        {
            name ??= roleName;
            try
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "describe-scoped" });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => DeletePermissions());

        var sessionName = FidelityContext.UniqueName("sim2real-desc-");
        var assumed = await RetryDenied(ctx, () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = role.Arn, RoleSessionName = sessionName }));
        var identity = assumed.AssumedRoleUser.Arn;
        var session = StsFor(ctx, assumed.Credentials);

        // Last printable ASCII character, just below the gap.
        var tilde = await RetryDenied(
            ctx,
            () => session.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Narrow, ScopedSessionDescription = "nightly~report" }));
        Ensure(tilde.ScopedPoliciesCount == 1, $"ScopedPoliciesCount {Py.Repr(tilde.ScopedPoliciesCount)}");
        Ensure(tilde.SessionInfo.Arn == identity, "SessionInfo.Arn differs from the calling session's ARN");

        // The refusal quotes U+007F back as the replacement character U+FFFD.
        var cases = (("U+007F", "nightly\u007freport", "nightly\ufffdreport"), ("U+00A0", "nightly\u00a0report", "nightly\u00a0report"));

        foreach (var (label, text, quoted) in new[] { cases.Item1, cases.Item2 })
        {
            var got = await ErrorOf(() => session.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
            {
                Policy = Narrow,
                ScopedSessionDescription = text,
            }));
            var want = ("ValidationError", $"1 validation error detected: Value '{quoted}' at 'scopedSessionDescription' failed to satisfy constraint: Member must satisfy regular expression pattern: {DescriptionPattern}");
            Ensure(got == want, $"a description holding {label} gave {Py.Repr(got)}, expected {Py.Repr(want)}");
        }

        // First character above the gap, in the same place.
        var above = await session.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
        {
            Policy = Narrow,
            ScopedSessionDescription = "nightly\u00a1report",
        });
        Ensure(above.ScopedPoliciesCount == 1, $"ScopedPoliciesCount {Py.Repr(above.ScopedPoliciesCount)}");
        Ensure(above.Credentials.AccessKeyId != tilde.Credentials.AccessKeyId, "two issues shared one key");
        var resolved = (await StsFor(ctx, above.Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        Ensure(resolved == identity, "credentials issued for U+00A1 resolve to another identity than the session");
    }

    /// <summary>
    /// Code and message of the error `call` raises; an issued credential fails the check.
    /// </summary>
    private static Task<(string Code, string Message)> ErrorOf<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, answer => $"the description was accepted: response keys {Py.Repr(answer)}");

    /// <summary>
    /// Repeat `call` while AccessDenied says a just-made role or grant has not reached STS.
    /// </summary>
    private static async Task<T> RetryDenied<T>(FidelityContext ctx, Func<Task<T>> call, int attempts = 8)
    {
        var wait = 1.0;

        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                double? budget = ctx.TimeLeftSeconds;
                budget = budget ?? 300.0;
                var final = attempt == attempts - 1 || budget < wait + 45;

                if (exc.ErrorCode != "AccessDenied" || final)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(wait));
            wait = Math.Min(wait * 2, 16.0);
        }

        throw Fail("unreachable");
    }

    private static AmazonSecurityTokenServiceClient StsFor(FidelityContext ctx, Credentials creds)
    {
        return ctx.StsClient(credentials: creds);
    }
}
