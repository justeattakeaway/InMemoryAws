// Translated from behavioral/sts/check_get_scoped_credentials_allow_all_scope_cannot_add_an_action_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-scoped-credentials-allow-all-scope-cannot-add-an-action-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetScopedCredentialsAllowAllScopeCannotAddAnActionDenied
{
    private const string Check = "get-scoped-credentials-allow-all-scope-cannot-add-an-action-denied";

    private static readonly string AllowAll = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "*", ["Resource"] = "*" }),
    });

    /// <summary>
    /// Credentials from GetScopedCredentials with an allow-all scope-down policy are still refused an
    /// action the role's own policy does not grant, and gain it only once the role grants it. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_credentials_temp_control-access_getscopedcredentials.html
    /// </summary>
    [Test]
    [DisplayName("sts.get-scoped-credentials-allow-all-scope-cannot-add-an-action-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-gsc-widen-");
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
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = trust,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = "grant",
            PolicyDocument = RolePolicy(roleArn, "iam:GetRole"),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = "grant" }),
            "NoSuchEntity"));

        var sessionName = "scoped-widen";
        var assumed = await Eventually(() => ctx.Sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = sessionName,
            DurationSeconds = 900,
        }));
        var sessionArn = $"arn:aws:sts::{ctx.Account}:assumed-role/{role}/{sessionName}";
        Ensure(assumed.AssumedRoleUser.Arn == sessionArn, $"AssumeRole returned session ARN {Py.Repr(assumed.AssumedRoleUser.Arn)}");
        var baseSts = ctx.StsClient(credentials: assumed.Credentials);

        var scoped = await Eventually(() => baseSts.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = AllowAll }));
        var scopedIam = ctx.IamClient(credentials: scoped.Credentials);
        var who = await ctx.StsClient(credentials: scoped.Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(who.Arn == sessionArn, $"scoped credentials act as {Py.Repr(who.Arn)}, not the session");

        // Positive control: an action both the role and the scope allow works.
        Role got = (await Eventually(() => scopedIam.GetRoleAsync(new GetRoleRequest { RoleName = role }))).Role;
        Ensure(got.Arn == roleArn, $"GetRole through the scoped credentials read {Py.Repr(got.Arn)}");

        // The scope allows every action, the role does not grant ListRoleTags: refused.
        var (code, message) = await Refusal(() => scopedIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role }));
        var expected = Denial(
            $"User: {sessionArn} is not authorized to perform: iam:ListRoleTags on resource: role {role} because no identity-based policy allows the iam:ListRoleTags action",
            message);
        Ensure((code, message) == ("AccessDenied", expected), $"ListRoleTags under an allow-all scope gave {Py.Repr(code)}: {Py.Repr(message)}");

        // Once the role grants it, the same scoped credentials can call it.
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = "grant",
            PolicyDocument = RolePolicy(roleArn, "iam:GetRole", "iam:ListRoleTags"),
        });
        List<IamTag> tagsSeen = ((await Eventually(() => scopedIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role }))).Tags ?? []);
        Ensure(
            tagsSeen.Any(x => Py.Equal(x, new IamTag { Key = "sim2real", Value = Check })),
            $"ListRoleTags after the role grant returned {Py.Repr(tagsSeen)}");
    }

    private static string RolePolicy(string roleArn, params string[] iamActions)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = ToJson(iamActions.ToList()), ["Resource"] = roleArn },
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetScopedCredentials", ["Resource"] = "*" }),
        });
    }

    /// <summary>
    /// `fn()` once IAM changes have propagated; refusals in `retry` are retried, bounded.
    /// </summary>
    private static async Task<T> Eventually<T>(Func<Task<T>> fn, List<string>? retry = null, int attempts = 10)
    {
        retry ??= ["AccessDenied"];
        var delay = 1.0;

        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (!retry.Contains(exc.ErrorCode) || attempt == attempts - 1)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; a success raises naming what came back.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, the call succeeded: {Py.Repr(result)}");

    /// <summary>
    /// The AccessDenied text `core` plus its per-request details suffix, whose console link must name the
    /// same authorization id the message ends with.
    /// </summary>
    private static string Denial(string core, string message)
    {
        var authId = Py.RSplit(message, " ", 1)[^1];
        var found = Py.Search(@"\. Go to (\S+) for complete details", message);
        var link = found.Success ? found.Groups[1].Value : "<no details link>";
        Ensure(
            link.EndsWith($"/authorization-details/{authId}", StringComparison.Ordinal),
            $"the denial's details link does not name its authorization id: {Py.Repr(message)}");
        return $"{core}. Go to {link} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authId}";
    }
}
