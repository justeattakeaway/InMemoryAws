// Translated from behavioral/sts/check_get_session_token_session_calls_to_iam_and_sts_operations.py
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

/// <summary>sts.get-session-token-session-calls-to-iam-and-sts-operations</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetSessionTokenSessionCallsToIamAndStsOperations
{
    private const string Check = "get-session-token-session-calls-to-iam-and-sts-operations";

    private const int PaceS = 2;
    private static readonly HashSet<string> FreshCredentialCodes = ["InvalidClientTokenId", "SignatureDoesNotMatch"];
    private static readonly HashSet<string> NotYet = ["AccessDenied", .. FreshCredentialCodes];
    private const string Policy = "sim2real-behav-gst-policy";

    // Each call a GetSessionToken session without MFA makes, and AWS's answer: "ok", or the error
    // code and message. "{op}" stands for the operation's name.
    private static readonly (string, string) RefusedBySts = ("AccessDenied", "Cannot call {op} with session credentials");
    private static readonly (string, string) TokenInvalid = ("InvalidClientTokenId", "The security token included in the request is invalid");
    private const string Junk = "not-an-encoded-authorization-message";
    // STS answers the junk message by its decoding, not with a session-credentials refusal.
    private static readonly (string, string) NotValid = ("InvalidAuthorizationMessageException", "Message is not valid: [-98, -117, 126, 106, 127, -98, -99, -54, 29, 121, -33, -102, -70, -40, 104, -82, 44, -38, -74, 42, 39, -6, 103, -84, -79, -88, 30]");
    private static readonly JsonNode? Expected = new JsonObject
    {
        ["iam:GetUser"] = ToJson(TokenInvalid),
        ["sts:GetAccessKeyInfo"] = "ok",
        ["sts:DecodeAuthorizationMessage"] = ToJson(NotValid),
        ["sts:GetFederationToken"] = ToJson(RefusedBySts),
        ["sts:GetSessionToken"] = ToJson(RefusedBySts),
        ["sts:AssumeRole"] = "ok",
        ["sts:GetCallerIdentity"] = "ok",
    };

    // AWS may append where to read a denial's full authorization details; the decision's own wording
    // ends before that suffix, which carries a per-request id.
    private static readonly Regex Details = new Regex(@"\. Go to https://\S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \S+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// A GetSessionToken session without MFA, under an allow-all user policy, is refused by IAM as an
    /// invalid token and by STS's GetFederationToken and GetSessionToken, each worded, while AssumeRole,
    /// GetCallerIdentity, GetAccessKeyInfo and DecodeAuthorizationMessage serve it. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_GetSessionToken.html
    /// </summary>
    [Test]
    [DisplayName("sts.get-session-token-session-calls-to-iam-and-sts-operations")]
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

        var userName = FidelityContext.UniqueName("sim2real-behav-gst-");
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

        var roleName = FidelityContext.UniqueName("sim2real-behav-gst-role-");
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

        // Positive control: the user's own long-term key reaches IAM and AssumeRole.
        var userIam = ctx.IamClient(credentials: longTerm);
        var userSts = ctx.StsClient(credentials: longTerm);
        var controlIam = await UntilSettled(ctx, () => userIam.GetUserAsync(new GetUserRequest { UserName = userName }));
        var controlRole = await UntilSettled(
            ctx,
            () => userSts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "sim2real-control" }));

        var c = await UntilSettledValue(ctx, () => userSts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 3600 }));
        var session = c.Credentials;
        var sIam = ctx.IamClient(credentials: session);
        var sSts = ctx.StsClient(credentials: session);
        var calls = new Dictionary<string, Func<Task>>
        {
            ["iam:GetUser"] = async () => await sIam.GetUserAsync(new GetUserRequest { UserName = userName }),
            ["sts:GetAccessKeyInfo"] = async () => await sSts.GetAccessKeyInfoAsync(new GetAccessKeyInfoRequest { AccessKeyId = keyId }),
            ["sts:DecodeAuthorizationMessage"] = async () => await sSts.DecodeAuthorizationMessageAsync(new DecodeAuthorizationMessageRequest
            {
                EncodedMessage = Junk,
            }),
            ["sts:GetFederationToken"] = async () => await sSts.GetFederationTokenAsync(new GetFederationTokenRequest { Name = "sim2real-gst" }),
            ["sts:GetSessionToken"] = async () => await sSts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 900 }),
            ["sts:AssumeRole"] = async () => await sSts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = "sim2real-from-gst",
            }),
            ["sts:GetCallerIdentity"] = async () => await sSts.GetCallerIdentityAsync(new GetCallerIdentityRequest()),
        };
        // The session's own identity answers first, so a refusal below is not a fresh credential.
        await Outcome(ctx, calls["sts:GetCallerIdentity"], retryFresh: true);

        var observed = new Dictionary<string, (string, string?)>();
        foreach (var (name, fn) in (calls.Select(x => (x.Key, x.Value))))
        {
            if (name is not ("iam:GetUser" or "sts:AssumeRole"))
            {
                observed[name] = await Outcome(ctx, fn);
            }
        }

        // The new role's trust is read by STS replicas that may lag the control's: retry AccessDenied.
        observed["sts:AssumeRole"] = await UntilSettled(ctx, calls["sts:AssumeRole"]);
        // IAM may not know a session minted seconds ago: a token refusal must outlast that window.
        observed["iam:GetUser"] = await Outcome(ctx, calls["iam:GetUser"], retryFresh: true, capS: 30.0);

        var want = new Dictionary<string, (string, string?)>();

        foreach (var (name, expected) in (Expected!.AsObject().Select(x => (x.Key, x.Value))))
        {
            if (Py.Equal(expected, "ok"))
            {
                want[name] = ("OK", null);
            }
            else
            {
                want[name] = ((string)expected![0]!, ((string)expected[1]!).Replace("{op}", Py.Partition(name, ":").After, StringComparison.Ordinal));
            }
        }

        Ensure(
            (controlIam, controlRole) == (("OK", null), ("OK", null)),
            $"the user's long-term key must reach GetUser and AssumeRole; got {Py.Repr(controlIam)}, {Py.Repr(controlRole)}");
        var wrong = want.Keys.Where(name => observed[name] != want[name]).Select(name => $"{name}: got {Py.Repr(observed[name])}").ToList();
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
    /// propagating is retried for up to cap_s; otherwise every code is the answer.
    /// </summary>
    private static async Task<(string, string?)> Outcome(FidelityContext ctx, Func<Task> fn, bool retryFresh = false, double capS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + Limit(ctx, capS);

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
    /// The outcome of fn once a new user's key and policy are in effect (bounded).
    /// </summary>
    private static async Task<(string, string?)> UntilSettled(FidelityContext ctx, Func<Task> fn)
    {
        var deadline = FidelityTime.Monotonic() + Limit(ctx, 90.0);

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
    /// fn's response once a new user's key and policy are in effect; raises past the bound.
    /// </summary>
    private static async Task<T> UntilSettledValue<T>(FidelityContext ctx, Func<Task<T>> fn)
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
                var code = exc.ErrorCode;

                if (!NotYet.Contains(code) || FidelityTime.Monotonic() >= deadline)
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
