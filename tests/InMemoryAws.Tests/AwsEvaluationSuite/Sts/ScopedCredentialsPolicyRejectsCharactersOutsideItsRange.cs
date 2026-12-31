// Translated from behavioral/sts/check_scoped_credentials_policy_rejects_characters_outside_its_range.py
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

/// <summary>sts.scoped-credentials-policy-rejects-characters-outside-its-range</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedCredentialsPolicyRejectsCharactersOutsideItsRange
{
    private const string Check = "scoped-credentials-policy-rejects-characters-outside-its-range";

    private const string Pattern = "[\\u0009\\u000A\\u000D\\u0020-\\u00FF]+";

    /// <summary>
    /// GetScopedCredentials refuses a Policy holding a raw U+0100 as a ValidationError naming the pattern,
    /// and issues the same document with U+00FF, U+0001, or U+0100 written as a JSON escape. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_GetScopedCredentials.html
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-credentials-policy-rejects-characters-outside-its-range")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var role = FidelityContext.UniqueName("sim2real-scope-chars-");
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
        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;

        async Task RemoveRole(string? name = null)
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

        ctx.OnCleanup(() => RemoveRole());

        JsonNode? grant = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("sts:GetScopedCredentials", "sts:GetCallerIdentity"),
                ["Resource"] = "*",
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "scope-own-session", PolicyDocument = Dumps(grant) });

        async Task RemoveGrant(string? name = null)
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

        ctx.OnCleanup(() => RemoveGrant());

        var sessionName = FidelityContext.UniqueName("sim2real-chars-");
        var parent = await PastPropagation(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = created.Arn, RoleSessionName = sessionName }));
        var sessionArn = parent.AssumedRoleUser.Arn;
        Ensure(
            sessionArn == $"arn:aws:sts::{ctx.Account}:assumed-role/{role}/{sessionName}",
            $"AssumeRole returned an ARN of {sessionArn.Length} characters");
        var caller = AsSession(ctx, parent.Credentials);

        // Legal neighbour at the top of the range: U+00FF sent as a raw character.
        var top = Scope("\u00ff", asciiOnly: false);
        Ensure(
            top.Contains("\u00ff", StringComparison.Ordinal) && !top.Contains("\\u00ff", StringComparison.Ordinal),
            $"document does not carry the raw character: {Py.Repr(top)}");
        var issued = await PastPropagation(ctx, () => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = top }));
        Ensure(issued.ScopedPoliciesCount == 1, $"ScopedPoliciesCount {Py.Repr(issued.ScopedPoliciesCount)}");
        var seen = (await AsSession(ctx, issued.Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        Ensure(seen == sessionArn, "credentials issued for U+00FF resolve to another identity than the session");

        // One past the range: U+0100 sent as a raw character.
        var above = Scope("\u0100", asciiOnly: false);
        var got = await Refusal(() => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = above }));
        var want = ("ValidationError", $"1 validation error detected: Value '{above}' at 'policy' failed to satisfy constraint: Member must satisfy regular expression pattern: {Pattern}", 400);
        Ensure(got == want, $"a raw U+0100 in Policy gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        // AWS issues a document holding the C0 control character U+0001, which the published pattern
        // leaves out; only the code point above U+00FF is refused.
        var controlIssue = await caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Scope("a\u0001b", asciiOnly: false) });
        Ensure(controlIssue.ScopedPoliciesCount == 1, $"U+0001 document ScopedPoliciesCount {Py.Repr(controlIssue.ScopedPoliciesCount)}");
        // Legal neighbour of the refused value: U+0100 as a JSON escape keeps the wire text in range.
        var escaped = Scope("\u0100", asciiOnly: true);
        Ensure(escaped.Contains("\\u0100", StringComparison.Ordinal), $"document does not carry the escape: {Py.Repr(escaped)}");
        var later = await caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = escaped });
        Ensure(later.ScopedPoliciesCount == 1, $"escaped document ScopedPoliciesCount {Py.Repr(later.ScopedPoliciesCount)}");
        var keys = new HashSet<string> { issued.Credentials.AccessKeyId, controlIssue.Credentials.AccessKeyId, later.Credentials.AccessKeyId };
        Ensure(keys.Count == 3, $"three issues returned {keys.Count} distinct access keys");
        var again = (await AsSession(ctx, later.Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        Ensure(again == sessionArn, "credentials issued after the refusal resolve to another identity");
    }

    /// <summary>
    /// A one-statement scope-down document whose condition value carries `label`.
    /// </summary>
    private static string Scope(string label, bool asciiOnly)
    {
        JsonNode? doc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "sts:GetCallerIdentity",
                ["Resource"] = "*",
                ["Condition"] = new JsonObject { ["StringNotEquals"] = new JsonObject { ["aws:RequestTag/marker"] = label } },
            }),
        };
        return Dumps(doc, ensureAscii: asciiOnly);
    }

    /// <summary>
    /// Code, message and status of the error `call` raises; an accepted call fails the check.
    /// </summary>
    private static async Task<(string, string, int)> Refusal<T>(Func<Task<T>> call)
    {
        T answer = default!;
        try
        {
            answer = await call();
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            return (err.ErrorCode, err.Message, (int)exc.StatusCode);
        }

        throw Fail($"the policy was accepted, issuing keys {Py.Repr(answer)}");
    }

    /// <summary>
    /// Run `call`, waiting out AccessDenied while a fresh role or grant reaches STS.
    /// </summary>
    private static async Task<T> PastPropagation<T>(FidelityContext ctx, Func<Task<T>> call, int attempts = 8)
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
                double? remaining = ctx.TimeLeftSeconds;
                remaining = remaining ?? 300.0;

                if (exc.ErrorCode != "AccessDenied" || attempt == attempts - 1 || remaining < pause + 45)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }

        throw Fail("unreachable");
    }

    private static AmazonSecurityTokenServiceClient AsSession(FidelityContext ctx, Credentials creds)
    {
        return ctx.StsClient(credentials: creds);
    }
}
