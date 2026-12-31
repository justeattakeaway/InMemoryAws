// Translated from behavioral/sts/check_get_federation_token_session_calls_to_sts_operations.py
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

/// <summary>sts.get-federation-token-session-calls-to-sts-operations</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenSessionCallsToStsOperations
{
    private const string Check = "get-federation-token-session-calls-to-sts-operations";

    private const int PaceS = 2;
    private static readonly HashSet<string> FreshCredentialCodes = new()
    {
        "InvalidClientTokenId",
        "SignatureDoesNotMatch",
    };
    private static readonly HashSet<string> NotYet = ["AccessDenied", .. FreshCredentialCodes];
    private const string Policy = "sim2real-behav-gft-policy";
    private const string Junk = "not-an-encoded-authorization-message";
    // STS answers the junk message by its decoding, not with a session-credentials refusal.
    private static readonly (string, string) NotValid = ("InvalidAuthorizationMessageException", "Message is not valid: [-98, -117, 126, 106, 127, -98, -99, -54, 29, 121, -33, -102, -70, -40, 104, -82, 44, -38, -74, 42, 39, -6, 103, -84, -79, -88, 30]");

    // Per caller and STS operation, AWS's answer: null for "ok", or the code and message ("{op}" is the
    // operation's name). A federated session may call only GetCallerIdentity; an assumed-role session
    // is refused only the token operations that need long-term credentials.
    private static readonly (string, string) Refused = ("AccessDenied", "Cannot call {op} with session credentials");
    private static readonly Dictionary<(string Caller, string Op), (string Code, string Message)?> Expected = new()
    {
        [("federated", "AssumeRole")] = ("AccessDenied", "Roles may not be assumed by federated users"),
        [("federated", "GetAccessKeyInfo")] = null,
        [("federated", "GetSessionToken")] = Refused,
        [("federated", "GetFederationToken")] = Refused,
        [("federated", "DecodeAuthorizationMessage")] = NotValid,
        [("federated", "GetCallerIdentity")] = null,
        [("assumed-role", "GetSessionToken")] = Refused,
        [("assumed-role", "GetAccessKeyInfo")] = null,
        [("assumed-role", "DecodeAuthorizationMessage")] = NotValid,
    };

    // AWS may append where to read a denial's full authorization details; the decision's own wording
    // ends before that suffix, which carries a per-request id.
    private static readonly Regex Details = new Regex(@"\. Go to https://\S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \S+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// A GetFederationToken session with an allow-all policy is refused AssumeRole, GetSessionToken and
    /// GetFederationToken, each worded, but served GetCallerIdentity, GetAccessKeyInfo and
    /// DecodeAuthorizationMessage; an assumed-role session is refused only GetSessionToken. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_GetFederationToken.html
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-session-calls-to-sts-operations")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var account = ctx.Account;
        var iam = ctx.Iam;
        JsonNode? allowAll = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "*", ["Resource"] = "*" }),
        };

        var userName = FidelityContext.UniqueName("sim2real-behav-gft-");
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }), "NoSuchEntity"));
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = userName, PolicyName = Policy, PolicyDocument = Dumps(allowAll) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = Policy }),
            "NoSuchEntity"));
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(Teardown(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId }),
            "NoSuchEntity"));
        var longTerm = new BasicAWSCredentials(keyId, key.SecretAccessKey);

        var roleName = FidelityContext.UniqueName("sim2real-behav-gft-role-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = Policy, PolicyDocument = Dumps(allowAll) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = Policy }),
            "NoSuchEntity"));

        var userSts = ctx.StsClient(credentials: longTerm);
        // Positive control: the user's long-term key may assume the role the federated session asks for.
        var control = await UntilSettled(
            ctx,
            () => userSts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "sim2real-control" }));
        var federated = Creds((await SettledValue(
            ctx,
            () => userSts.GetFederationTokenAsync(new GetFederationTokenRequest
            {
                Name = "sim2real-gft",
                Policy = Dumps(allowAll),
                DurationSeconds = 900,
            }))).Credentials);
        var assumed = Creds((await SettledValue(
            ctx,
            () => userSts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "sim2real-role-session" }))).Credentials);

        Dictionary<string, Func<Task>> Operations(AmazonSecurityTokenServiceClient sts)
        {
            return new Dictionary<string, Func<Task>>
            {
                ["AssumeRole"] = () => sts.AssumeRoleAsync(new AssumeRoleRequest
                {
                    RoleArn = roleArn,
                    RoleSessionName = "sim2real-nested",
                }),
                ["GetAccessKeyInfo"] = () => sts.GetAccessKeyInfoAsync(new GetAccessKeyInfoRequest { AccessKeyId = keyId }),
                ["GetSessionToken"] = () => sts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 900 }),
                ["GetFederationToken"] = () => sts.GetFederationTokenAsync(new GetFederationTokenRequest { Name = "sim2real-nested" }),
                ["DecodeAuthorizationMessage"] = () => sts.DecodeAuthorizationMessageAsync(new DecodeAuthorizationMessageRequest
                {
                    EncodedMessage = Junk,
                }),
                ["GetCallerIdentity"] = () => sts.GetCallerIdentityAsync(new GetCallerIdentityRequest()),
            };
        }

        var observed = new Dictionary<(string Caller, string Op), (string, string?)>();

        foreach (var (caller, creds) in new[] { ("federated", federated), ("assumed-role", assumed) })
        {
            var ops = Operations(ctx.StsClient(credentials: creds));
            // The session's identity answers first, so no refusal below is a credential still settling.
            await Outcome(ctx, ops["GetCallerIdentity"], retryFresh: true);

            if (caller == "assumed-role")
            {
                // The role's allow-all policy is in effect once an action it alone allows succeeds; a
                // new role's policy can take minutes to reach every STS replica.
                await UntilSettled(ctx, ops["GetAccessKeyInfo"], capS: 300.0);
            }

            foreach (var (op, fn) in ops)
            {
                if (Expected.ContainsKey((caller, op)))
                {
                    observed[(caller, op)] = await Outcome(ctx, fn);
                }
            }
        }

        var want = new Dictionary<(string Caller, string Op), (string, string?)>();

        foreach (var (key_, expected) in Expected)
        {
            want[key_] = expected is null ? ("OK", null) : (expected.Value.Code, expected.Value.Message.Replace("{op}", key_.Op, StringComparison.Ordinal));
        }

        Ensure(control == ("OK", null), $"the user's own key must assume the role; got {Py.Repr(control)}");
        var wrong = want.Keys.Where(k => observed[k] != want[k]).Select(k => $"{Py.Repr(k)}: got {Py.Repr(observed[k])}").ToList();
        // Only the mismatches, so every one fits the report.
        Ensure(wrong.Count == 0, string.Join("; ", wrong).Replace(account, "<account>", StringComparison.Ordinal));
    }

    /// <summary>
    /// A denial message without the per-request authorization-details suffix.
    /// </summary>
    private static string? Plain(string? message)
    {
        return !string.IsNullOrEmpty(message) ? Details.Replace(message, "") : message;
    }

    private static AWSCredentials Creds(Credentials c)
    {
        return new SessionAWSCredentials(c.AccessKeyId, c.SecretAccessKey, c.SessionToken);
    }

    /// <summary>
    /// A wait's length: cap_s, or less when the runner stops the check sooner.
    /// </summary>
    private static double Limit(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 10.0));
    }

    /// <summary>
    /// ("OK", None) on success, else (code, message). With retry_fresh, a code of credentials still
    /// propagating is retried within a bound; otherwise every code is the answer.
    /// </summary>
    private static async Task<(string, string?)> Outcome(FidelityContext ctx, Func<Task> fn, bool retryFresh = false)
    {
        var deadline = FidelityTime.Monotonic() + Limit(ctx, 60.0);

        while (true)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;
                var fresh = FreshCredentialCodes.Contains(err.ErrorCode);

                if (retryFresh && fresh && FidelityTime.Monotonic() < deadline)
                {
                    await FidelityTime.Delay(TimeSpan.FromSeconds(2));
                    continue;
                }

                return (err.ErrorCode, Plain(err.Message));
            }

            return ("OK", null);
        }
    }

    /// <summary>
    /// The outcome of fn once a new user's key and policies are in effect (bounded by cap_s).
    /// </summary>
    private static async Task<(string, string?)> UntilSettled(FidelityContext ctx, Func<Task> fn, double capS = 90.0)
    {
        var deadline = FidelityTime.Monotonic() + Limit(ctx, capS);

        while (true)
        {
            var got = await Outcome(ctx, fn, retryFresh: true);

            if (!NotYet.Contains(got.Item1) || FidelityTime.Monotonic() >= deadline)
            {
                return got;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// The response of fn once a new user's key and policies apply; raises past the bound.
    /// </summary>
    private static async Task<T> SettledValue<T>(FidelityContext ctx, Func<Task<T>> fn)
    {
        var deadline = FidelityTime.Monotonic() + Limit(ctx, 90.0);

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (!NotYet.Contains(exc.ErrorCode) || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static Func<Task> Teardown(Func<Task> undo, params string[] notFound)
    {
        async Task RunUndo()
        {
            // pacing between mutating calls
            await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));

            try
            {
                await undo();
            }
            catch (AmazonServiceException exc)
            {
                if (notFound.Contains(exc.ErrorCode))
                {
                    return;
                }

                throw;
            }
        }

        return RunUndo;
    }
}
