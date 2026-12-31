// Translated from behavioral/sts/check_scoped_credentials_policy_and_description_character_edges.py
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

/// <summary>sts.scoped-credentials-policy-and-description-character-edges</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedCredentialsPolicyAndDescriptionCharacterEdges
{
    private const string Check = "scoped-credentials-policy-and-description-character-edges";

    private const string PolicyPattern = "[\\u0009\\u000A\\u000D\\u0020-\\u00FF]+";
    private const string DescriptionPattern = "[\\u0009\\u000A\\u000D\\u0020-\\u007E\\u00A1-\\u00FF]*";

    /// <summary>
    /// GetScopedCredentials takes U+00FF in a policy and U+00A1 in a description, and refuses U+0100 in the
    /// policy and U+00A0 in the description as pattern ValidationErrors.
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-credentials-policy-and-description-character-edges")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var role = FidelityContext.UniqueName("sim2real-behav-scoped-chars-");

        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;

        async Task DeleteRole(string? name = null)
        {
            name ??= role;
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
        Ensure(roleArn == $"arn:aws:iam::{ctx.Account}:role/{role}", $"CreateRole returned an ARN of {roleArn.Length} chars");

        JsonNode? grant = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetScopedCredentials", ["Resource"] = "*" }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "scope-own-session", PolicyDocument = Dumps(grant) });

        async Task DeleteGrant(string? name = null)
        {
            name ??= role;
            try
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "scope-own-session" });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => DeleteGrant());

        var assumed = await RetryDenied(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "chars-session" }));
        var sessionArn = assumed.AssumedRoleUser.Arn;
        Ensure(
            sessionArn == $"arn:aws:sts::{ctx.Account}:assumed-role/{role}/chars-session",
            $"AssumeRole returned an assumed-role ARN of {sessionArn.Length} chars");
        var caller = AsClient(
            ctx,
            assumed.Credentials,
            maxAttempts: 1);

        // U+00FF, the last character the policy pattern allows, is issued; the credentials keep the identity.
        var legal = await RetryDenied(ctx, () => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = PolicyWith("\u00ff") }));
        Ensure(legal.ScopedPoliciesCount == 1, $"ScopedPoliciesCount {Py.Repr(legal.ScopedPoliciesCount)}");
        var who = await AsClient(
            ctx,
            legal.Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(who.Arn == sessionArn, "the scoped credentials resolve to a different principal");

        var badPolicy = PolicyWith("\u0100");
        var got = await Refusal(() => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = badPolicy }));
        Ensure(
            got == ("ValidationError", $"1 validation error detected: Value '{badPolicy}' at 'policy' failed to satisfy constraint: Member must satisfy regular expression pattern: {PolicyPattern}", 400),
            $"a policy holding U+0100 gave {Py.Repr(got.Item1)} ({got.Item3}): {Py.Repr(got.Item2)}");

        // U+00A1 opens the description's upper range; U+00A0 sits in the gap below it.
        var described = await caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
        {
            DurationSeconds = 900,
            ScopedSessionDescription = "audit\u00a1run",
        });
        Ensure(described.ScopedPoliciesCount == 0, $"ScopedPoliciesCount {Py.Repr(described.ScopedPoliciesCount)}");
        who = await AsClient(
            ctx,
            described.Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(who.Arn == sessionArn, "the described scoped credentials resolve to a different principal");

        var badDescription = "audit\u00a0run";
        got = await Refusal(() => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
        {
            DurationSeconds = 900,
            ScopedSessionDescription = badDescription,
        }));
        Ensure(
            got == ("ValidationError", $"1 validation error detected: Value '{badDescription}' at 'scopedSessionDescription' failed to satisfy constraint: Member must satisfy regular expression pattern: {DescriptionPattern}", 400),
            $"a description holding U+00A0 gave {Py.Repr(got.Item1)} ({got.Item3}): {Py.Repr(got.Item2)}");
    }

    /// <summary>
    /// Code, message and HTTP status of the ClientError `call` raises; a success fails the check.
    /// </summary>
    private static async Task<(string, string, int)> Refusal(Func<Task<GetScopedCredentialsResponse>> call)
    {
        GetScopedCredentialsResponse answer = default!;
        try
        {
            answer = await call();
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            return (err.ErrorCode, err.Message, (int)exc.StatusCode);
        }

        throw Fail($"the request was accepted instead of refused: ScopedPoliciesCount {Py.Repr(answer.ScopedPoliciesCount)}");
    }

    /// <summary>
    /// `call()`, repeated with backoff while a just-created role or grant still reads AccessDenied.
    /// </summary>
    private static async Task<T> RetryDenied<T>(FidelityContext ctx, Func<Task<T>> call, int attempts = 8)
    {
        var pause = 1.0;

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

                if (exc.ErrorCode != "AccessDenied" || attempt == attempts - 1 || left < 60)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// A valid scope-down policy whose condition value carries `char`.
    /// </summary>
    private static string PolicyWith(string charValue)
    {
        return Dumps(
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" },
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = "s3:ListBucket",
                        ["Resource"] = "*",
                        ["Condition"] = new JsonObject { ["StringLike"] = new JsonObject { ["s3:prefix"] = $"reports{charValue}/*" } },
                    }),
            },
            ensureAscii: false);
    }

    private static AmazonSecurityTokenServiceClient AsClient(FidelityContext ctx, Credentials creds, int maxAttempts = 3)
    {
        return ctx.StsClient(
            credentials: creds, maxAttempts: maxAttempts);
    }
}
