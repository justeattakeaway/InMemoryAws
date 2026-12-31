// Translated from behavioral/sts/check_scoped_credentials_layer_a_narrower_policy_on_the_same_session.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.scoped-credentials-layer-a-narrower-policy-on-the-same-session</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedCredentialsLayerANarrowerPolicyOnTheSameSession
{
    private const string Check = "scoped-credentials-layer-a-narrower-policy-on-the-same-session";

    private static readonly Regex AccessKey = new Regex(@"^ASIA[A-Z0-9]{16}$", RegexOptions.CultureInvariant);
    private const int SessionS = 3600;
    private const int LayerS = 1800;
    private const int ToleranceS = 5;

    /// <summary>
    /// GetScopedCredentials keeps the session's ARN, id and source identity, counts each scope-down layer,
    /// refuses on a layer's credentials an action an earlier layer allows but that layer drops, and sets
    /// the expiration to DurationSeconds or, without it, the calling credentials' expiration.
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-credentials-layer-a-narrower-policy-on-the-same-session")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var roleName = FidelityContext.UniqueName("sim2real-behav-scoped-");
        var sessionName = FidelityContext.UniqueName("sim2real-behav-sess-");
        var sourceIdentity = FidelityContext.UniqueName("sim2real-src-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:SetSourceIdentity"),
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;

        async Task DropRole(string? name = null)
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

        ctx.OnCleanup(() => DropRole());

        JsonNode? rolePolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetScopedCredentials", ["Resource"] = "*" },
                new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray("iam:GetRole", "iam:ListRoleTags"), ["Resource"] = roleArn }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "scoped-session",
            PolicyDocument = Dumps(rolePolicy),
        });

        async Task DropPolicy(string? name = null)
        {
            name ??= roleName;
            try
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "scoped-session" });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => DropPolicy());

        var assumed = await Retry(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = sessionName,
                SourceIdentity = sourceIdentity,
                DurationSeconds = SessionS,
            }),
            ["AccessDenied"]);
        var parent = assumed.Credentials;
        var assumedArn = assumed.AssumedRoleUser.Arn;
        var assumedId = assumed.AssumedRoleUser.AssumedRoleId;
        Ensure(
            Py.FullMatch($@"arn:aws[a-z-]*:sts::{ctx.Account}:assumed-role/{Regex.Escape(roleName)}/{Regex.Escape(sessionName)}", assumedArn).Success,
            $"AssumeRole returned an ARN of length {assumedArn.Length} not naming the role and session");

        var parentSts = ctx.StsClient(credentials: parent);
        var parentIam = ctx.IamClient(credentials: parent);
        // The session's inline policy may take a moment to apply to a fresh session.
        var tagsSeen = await Retry(ctx, () => parentIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = roleName }), ["AccessDenied"]);
        Ensure(
            Py.Equal((tagsSeen.Tags ?? []), new List<IamTag> { new IamTag { Key = "sim2real", Value = Check } }),
            $"parent tags {Py.Repr((tagsSeen.Tags ?? []))}");

        JsonNode? layerOne = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("iam:GetRole", "sts:GetScopedCredentials"),
                ["Resource"] = "*",
            }),
        };
        var first = await Retry(
            ctx,
            () => parentSts.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
            {
                Policy = Dumps(layerOne),
                DurationSeconds = LayerS,
                ScopedSessionDescription = "read the role only",
            }),
            ["AccessDenied"]);
        CheckLayer(first, "first layer", 1, assumedArn, assumedId, sourceIdentity);
        var firstCreds = first.Credentials;
        Ensure(firstCreds.AccessKeyId != parent.AccessKeyId, "the scoped key reuses the parent's");
        // Both expirations are the target's own: the layer, issued after the session, for _LAYER_S.
        var outlives = (At(parent.Expiration) - At(firstCreds.Expiration)).TotalSeconds;
        Ensure(
            0 < outlives && outlives <= (SessionS - LayerS) + ToleranceS,
            $"the {SessionS} s session expires {outlives:F0} s after its {LayerS} s first layer");

        var firstSts = ctx.StsClient(credentials: firstCreds);
        var firstIam = ctx.IamClient(credentials: firstCreds);
        var who = await Retry(ctx, () => firstSts.GetCallerIdentityAsync(new GetCallerIdentityRequest()), ["InvalidClientTokenId"]);
        Ensure(who.Arn == assumedArn, $"scoped credentials authenticate as {Py.Repr(who.Arn)}");
        Ensure(who.UserId == assumedId, $"scoped credentials carry UserId {Py.Repr(who.UserId)}");
        var got = (await firstIam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(got.Arn == roleArn, $"GetRole through the scoped layer returned {Py.Repr(got.Arn)}");

        var (code, message) = await Error(() => firstIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = roleName }));
        var expected = SessionPolicyDenial(message, assumedArn, "ListRoleTags", roleName);
        Ensure((code, message) == ("AccessDenied", expected), $"ListRoleTags outside the scope-down layer gave {Py.Repr(code)}: {Py.Repr(message)}");
        var still = ((await parentIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = roleName })).Tags ?? []);
        Ensure(Py.Equal(still, new List<IamTag> { new IamTag { Key = "sim2real", Value = Check } }), $"parent session lost access: {Py.Repr(still)}");

        // The second layer drops iam:GetRole, which the role and the first layer both allow.
        JsonNode? layerTwo = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetScopedCredentials", ["Resource"] = "*" }),
        };
        var second = await firstSts.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Dumps(layerTwo) });
        CheckLayer(second, "second layer", 2, assumedArn, assumedId, sourceIdentity);
        Ensure(
            At(second.Credentials.Expiration) == At(firstCreds.Expiration),
            $"second layer without DurationSeconds expires at {Py.Repr(At(second.Credentials.Expiration))}, not the calling layer's {Py.Repr(At(firstCreds.Expiration))}");
        var secondSts = ctx.StsClient(credentials: second.Credentials);
        var secondIam = ctx.IamClient(credentials: second.Credentials);
        // Positive control: the one action the second layer keeps still works on its credentials.
        var third = await Retry(
            ctx,
            () => secondSts.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Dumps(layerTwo) }),
            ["InvalidClientTokenId"]);
        CheckLayer(third, "third layer", 3, assumedArn, assumedId, sourceIdentity);
        // Each layer carries one more policy in its token, so the token's share of its limit grows.
        var shares = new[] { first, second, third }.Select(r => r.SessionTokenUtilization!.Value).ToList();
        Ensure(
            0 < shares[0] && shares[0] <= shares[1] && shares[1] <= shares[2] && shares[2] <= 100,
            $"SessionTokenUtilization by layer {Py.Repr(shares)}");
        (code, message) = await Error(() => secondIam.GetRoleAsync(new GetRoleRequest { RoleName = roleName }));
        expected = SessionPolicyDenial(message, assumedArn, "GetRole", roleName);
        Ensure((code, message) == ("AccessDenied", expected), $"GetRole through the second layer gave {Py.Repr(code)}: {Py.Repr(message)}");
        var again = (await firstIam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(again.Arn == roleArn, $"GetRole through the first layer now returns {Py.Repr(again.Arn)}");
    }

    /// <summary>
    /// The (Error.Code, Error.Message) `fn` raises; an unexpected success raises too.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be refused, but it succeeded: {Py.Repr(result)}");

    /// <summary>
    /// The AccessDenied text for an IAM action no session policy allows, built from known values; the
    /// console link and the per-request authorization id are taken from `message` as masked.
    /// </summary>
    private static string SessionPolicyDenial(string message, string arn, string action, string role)
    {
        var link = Py.Search(@" Go to (https://\S+) for complete details", message);
        var authId = Py.RSplit(message, " ", 1)[^1];
        Ensure(Py.FullMatch(@"[a-z0-9]{8,64}", authId).Success, $"authorization id of length {authId.Length}");
        return $"User: {arn} is not authorized to perform: iam:{action} on resource: role {role} because no session policy allows the iam:{action} action. Go to {(link.Success ? link.Groups[1].Value : "<no console link>")} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authId}";
    }

    /// <summary>
    /// Call `fn` until it stops raising one of `codes`, which IAM propagation may produce.
    /// </summary>
    private static async Task<T> Retry<T>(FidelityContext ctx, Func<Task<T>> fn, string[] codes, int attempts = 8)
    {
        var delay = 1.0;

        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                double? left = ctx.TimeLeftSeconds;
                left = left ?? 600.0;
                var last = attempt == attempts - 1 || left < delay + 60;

                if (!codes.Contains(exc.ErrorCode) || last)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// One scope-down layer: fresh credentials of the same session, its source identity and count.
    /// </summary>
    private static void CheckLayer(GetScopedCredentialsResponse resp, string label, int count, string arn, string sessionId, string source)
    {
        Ensure(resp.ScopedPoliciesCount == count, $"{label}: ScopedPoliciesCount {Py.Repr(resp.ScopedPoliciesCount)}");
        Ensure(resp.SessionInfo.Arn == arn, $"{label}: SessionInfo.Arn {Py.Repr(resp.SessionInfo.Arn)} is not the calling session's ARN");
        Ensure(
            resp.SessionInfo.ScopedSessionId == sessionId,
            $"{label}: ScopedSessionId {Py.Repr(resp.SessionInfo.ScopedSessionId)} is not the session's id");
        Ensure(resp.SourceIdentity == source, $"{label}: SourceIdentity {Py.Repr(resp.SourceIdentity)}, expected the value set at AssumeRole");
        var creds = resp.Credentials;
        Ensure(
            Py.MatchStart(AccessKey, creds.AccessKeyId).Success,
            $"{label}: AccessKeyId has length {creds.AccessKeyId.Length} and does not match ASIA...");
        Ensure(!string.IsNullOrEmpty(creds.SecretAccessKey) && !string.IsNullOrEmpty(creds.SessionToken), $"{label}: a credential part is empty");
        var size = resp.SessionTokenSize!.Value;
        Ensure(
            size == Encoding.UTF8.GetBytes(creds.SessionToken).Length,
            $"{label}: SessionTokenSize {Py.Repr(size)} differs from the token's {creds.SessionToken.Length} bytes");
    }
}
