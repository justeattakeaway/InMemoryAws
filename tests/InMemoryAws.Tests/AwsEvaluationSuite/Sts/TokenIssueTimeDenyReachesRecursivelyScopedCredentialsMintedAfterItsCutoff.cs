// Translated from behavioral/sts/check_token_issue_time_deny_reaches_recursively_scoped_credentials_minted_after_its_cutoff.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.token-issue-time-deny-reaches-recursively-scoped-credentials-minted-after-its-cutoff</summary>
[Category("AwsEvaluationSuite")]
public sealed class TokenIssueTimeDenyReachesRecursivelyScopedCredentialsMintedAfterItsCutoff
{
    private const string Check = "token-issue-time-deny-reaches-recursively-scoped-credentials-minted-after-its-cutoff";

    private const int ParentS = 3600;
    private const int FirstLayerS = 1800;
    private const int SecondLayerS = 900;
    private const int FreshS = 900;
    private static readonly (string, string) Propagation = ("AccessDenied", "InvalidClientTokenId");
    private const string WorkPolicy = "scoped-work";
    private const string RevokePolicy = "revoke-before-cutoff";

    /// <summary>
    /// A Deny on aws:TokenIssueTime before a cutoff refuses a session and its scoped and recursively scoped
    /// credentials even when those were minted after the cutoff, since they keep the session's issue time,
    /// while a fresh session of the same role issued after the cutoff is still served. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_credentials_temp_control-access_getscopedcredentials.html
    /// </summary>
    [Test]
    [DisplayName("sts.token-issue-time-deny-reaches-recursively-scoped-credentials-minted-after-its-cutoff")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var roleName = FidelityContext.UniqueName("sim2real-behav-tit-");
        var sessionName = FidelityContext.UniqueName("sim2real-tit-sess-");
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
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));

        JsonNode? work = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetScopedCredentials", ["Resource"] = "*" },
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:GetRole", ["Resource"] = roleArn }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = WorkPolicy, PolicyDocument = Dumps(work) });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = WorkPolicy }),
            "NoSuchEntity"));

        var parent = await UntilServed(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName, DurationSeconds = ParentS }),
            "AssumeRole on the new role");
        var sessionArn = parent.AssumedRoleUser.Arn;
        var aCreds = parent.Credentials;
        var aSts = ctx.StsClient(credentials: aCreds);
        var aIam = ctx.IamClient(credentials: aCreds);
        var got = await UntilServed(ctx, () => aIam.GetRoleAsync(new GetRoleRequest { RoleName = roleName }), "GetRole by the parent session");
        Ensure(((GetRoleResponse)got!).Role.RoleName == roleName, $"GetRole named {Py.Repr(((GetRoleResponse)got!).Role.RoleName)}");

        // The cutoff sits strictly after the parent session's issue second, on STS's own clock.
        var cutoff = Issued(aCreds, ParentS) + TimeSpan.FromSeconds(2);
        await ServerTimePast(ctx, aSts, cutoff);

        JsonNode? layer = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("iam:GetRole", "sts:GetScopedCredentials"),
                ["Resource"] = "*",
            }),
        };
        var first = await UntilServed(
            ctx,
            () => aSts.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Dumps(layer), DurationSeconds = FirstLayerS }),
            "GetScopedCredentials on the parent session");
        var bCreds = first.Credentials;
        var bSts = ctx.StsClient(credentials: bCreds);
        var second = await UntilServed(
            ctx,
            () => bSts.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Dumps(layer), DurationSeconds = SecondLayerS }),
            "GetScopedCredentials on the scoped credentials");
        var cCreds = second.Credentials;
        Ensure(second.ScopedPoliciesCount == 2, $"the recursive call reports ScopedPoliciesCount {Py.Repr(second.ScopedPoliciesCount)}, expected 2");
        Ensure(second.SessionInfo.Arn == sessionArn, "the recursive layer changed the session ARN");

        var fresh = await UntilServed(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName, DurationSeconds = FreshS }),
            "AssumeRole for the fresh session");
        var dCreds = fresh.Credentials;

        foreach (var (label, creds, duration) in new[]
        {
            ("first layer", bCreds, FirstLayerS),
            ("second layer", cCreds, SecondLayerS),
            ("fresh session", dCreds, FreshS),
        })
        {
            var issued = Issued(creds, duration);
            Ensure(
                issued >= cutoff,
                $"the {label} was minted at {issued.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}, not after the cutoff {cutoff.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}");
        }

        var bIam = ctx.IamClient(credentials: bCreds);
        var cIam = ctx.IamClient(credentials: cCreds);
        var dIam = ctx.IamClient(credentials: dCreds);

        foreach (var (label, client) in new[] { ("first layer", bIam), ("second layer", cIam), ("fresh session", dIam) })
        {
            var seen = await UntilServed(ctx, () => client.GetRoleAsync(new GetRoleRequest { RoleName = roleName }), $"GetRole by the {label}");
            Ensure(seen.Role.Arn == roleArn, $"GetRole by the {label} returned another role");
        }

        JsonNode? revoke = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Deny",
                ["Action"] = "iam:GetRole",
                ["Resource"] = roleArn,
                ["Condition"] = new JsonObject
                {
                    ["DateLessThan"] = new JsonObject
                    {
                        ["aws:TokenIssueTime"] = cutoff.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                    },
                },
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = RevokePolicy, PolicyDocument = Dumps(revoke) });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = RevokePolicy }),
            "NoSuchEntity"));

        var baseValue = $"User: {sessionArn} is not authorized to perform: iam:GetRole on resource: role {roleName} with an explicit deny in an identity-based policy";

        foreach (var (label, client) in new[] { ("parent session", aIam), ("first layer", bIam), ("second layer", cIam) })
        {
            var refused = await UntilRefused(ctx, () => client.GetRoleAsync(new GetRoleRequest { RoleName = roleName }), $"GetRole by the {label}");
            var (link, authId) = AuthorizationDetails(refused.Item2);
            var expected = $"{baseValue}. Go to {link} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authId}";
            Ensure(refused == ("AccessDenied", expected), $"{label} refusal {Py.Repr(refused)}, expected {Py.Repr(expected)}");
        }

        var still = await dIam.GetRoleAsync(new GetRoleRequest { RoleName = roleName });
        Ensure(still.Role.Arn == roleArn, "the session issued after the cutoff lost GetRole");
        JsonNode? attached = Document((await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = roleName, PolicyName = RevokePolicy })).PolicyDocument);
        Ensure(Py.Equal(attached!["Statement"]![0]!["Effect"], "Deny"), $"the revoke policy reads back as {Py.Repr(attached)}");
    }

    /// <summary>
    /// The console link and per-request authorization id AWS appends to a refusal; the link must end in
    /// that id.
    /// </summary>
    private static (string, string) AuthorizationDetails(string message)
    {
        var authId = Py.RSplit(message, " ", 1)[^1];
        Ensure(Py.FullMatch(@"[a-z0-9]{8,64}", authId).Success, $"authorization id of length {authId.Length}");
        var link = Py.Search(@" Go to (https://\S+) for complete details", message);
        Ensure(
            link.Success && link.Groups[1].Value.EndsWith($"/authorization-details/{authId}", StringComparison.Ordinal),
            "the refusal names no console link ending in its own authorization id");
        return (link.Groups[1].Value, authId);
    }

    private static double Budget(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(5.0, Math.Min(capS, left!.Value - 60.0));
    }

    /// <summary>
    /// Call `fn` until it succeeds; AccessDenied and InvalidClientTokenId are IAM propagation.
    /// </summary>
    private static async Task<T> UntilServed<T>(FidelityContext ctx, Func<Task<T>> fn, string what, double capS = 120.0)
    {
        var deadline = FidelityTime.Monotonic() + Budget(ctx, capS);
        var delay = 1.0;

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (!new[] { Propagation.Item1, Propagation.Item2 }.Contains(exc.ErrorCode) || FidelityTime.Monotonic() > deadline)
                {
                    throw Fail($"{what} was never served: {exc.Message}");
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 2.0);
        }
    }

    /// <summary>
    /// Call `fn` until it is refused with AccessDenied, which a policy change reaches in time.
    /// </summary>
    private static async Task<(string, string)> UntilRefused(FidelityContext ctx, Func<Task> fn, string what, double capS = 120.0)
    {
        var deadline = FidelityTime.Monotonic() + Budget(ctx, capS);

        while (true)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode == "AccessDenied")
                {
                    return (exc.ErrorCode, exc.Message);
                }

                throw;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"{what} was still served after the Deny was attached");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }

    /// <summary>
    /// Read STS's own Date header until it is later than `instant`.
    /// </summary>
    private static async Task<DateTimeOffset> ServerTimePast(FidelityContext ctx, AmazonSecurityTokenServiceClient sts, DateTimeOffset instant)
    {
        var clock = new ServerClock(sts);
        var deadline = FidelityTime.Monotonic() + Budget(ctx, 30.0);

        while (true)
        {
            await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            var now = clock.Now;

            if (now > instant)
            {
                return now;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail(
                    $"the server clock read {now.ToString("O", System.Globalization.CultureInfo.InvariantCulture)} and never passed {instant.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }

    private static DateTimeOffset Issued(Credentials creds, int durationS)
    {
        return At(creds.Expiration) - TimeSpan.FromSeconds(durationS);
    }
}
