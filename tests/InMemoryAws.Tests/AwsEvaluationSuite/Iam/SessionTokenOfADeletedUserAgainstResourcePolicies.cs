// Translated from behavioral/iam/check_session_token_of_a_deleted_user_against_resource_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.session-token-of-a-deleted-user-against-resource-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class SessionTokenOfADeletedUserAgainstResourcePolicies
{
    private const string Check = "session-token-of-a-deleted-user-against-resource-policies";

    private const int PaceS = 2;
    private const double WaitS = 120.0;
    private const int Streak = 3;
    private static readonly HashSet<string> FreshCredentialCodes = new()
    {
        "InvalidClientTokenId",
        "SignatureDoesNotMatch",
    };
    private const string Policy = "sim2real-behav-deluser-policy";

    // Per phase and probe: "ok", or "denied" (AccessDenied with SQS's no-policy wording). Probes: the
    // session's identity, SendMessage to the queue whose policy names the user ARN, and
    // GetQueueAttributes, which only the user's own policy grants.
    // A deleted identity's session credential, once the deletion reaches STS and the services.
    private static readonly (string, string) InvalidToken = ("InvalidClientTokenId", "The security token included in the request is invalid.");
    private static readonly Dictionary<(string, string), string> Expected = new Dictionary<(string, string), string>
    {
        [("live", "identity")] = "ok",
        [("live", "send_user_grant")] = "ok",
        [("live", "read_identity_grant")] = "ok",
        [("deleted", "identity")] = "invalid-token",
        [("deleted", "send_user_grant")] = "invalid-token",
        [("deleted", "read_identity_grant")] = "invalid-token",
    };
    // The user grant's Principal once the user is gone: its unique id, not its ARN.
    private const string ExpectedStored = "unique-id";

    // AWS may append where to read a denial's full authorization details; the decision's own wording
    // ends before that suffix, which carries a per-request id.
    private static readonly Regex Details = new Regex(@"\. Go to https://\S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \S+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Once its IAM user is deleted, a GetSessionToken session's credential is refused as an invalid token
    /// by STS and SQS alike, even where a queue grant named the user, which reads back as the user's unique
    /// id. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_identifiers.html#identifiers-unique-ids
    /// </summary>
    [Test]
    [DisplayName("iam.session-token-of-a-deleted-user-against-resource-policies")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "SQS does not apply the caller's IAM policies: nor does it refuse the sessions of a deleted user")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var account = ctx.Account;
        var region = ctx.Region;
        var iam = ctx.Iam;
        var sqs = ctx.Sqs;

        var queueName = FidelityContext.UniqueName("sim2real-behav-deluser-");
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queueName,
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), "AWS.SimpleQueueService.NonExistentQueue"));
        var queueArn = $"arn:aws:sqs:{region}:{account}:{queueName}";

        var userName = FidelityContext.UniqueName("sim2real-behav-deluser-");
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        var userArn = (await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = userName,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).User.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }), "NoSuchEntity"));
        JsonNode? grant = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetSessionToken", ["Resource"] = "*" },
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "sqs:GetQueueAttributes", ["Resource"] = queueArn }),
        };
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = userName, PolicyName = Policy, PolicyDocument = Dumps(grant) });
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

        JsonNode? doc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = userArn },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
            }),
        };
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        await PutQueuePolicy(ctx, sqs, url, doc?.DeepClone());

        var session = await SessionToken(ctx, longTerm);
        var stsS = ctx.StsClient(credentials: session);
        var sqsS = ctx.Client(credentials: session);
        var probes = new Dictionary<string, Func<Task>>
        {
            ["identity"] = () => stsS.GetCallerIdentityAsync(new GetCallerIdentityRequest()),
            ["send_user_grant"] = () => Send(sqsS, url),
            ["read_identity_grant"] = () => sqsS.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url,
                AttributeNames = ["QueueArn"],
            }),
        };

        var observed = new Dictionary<(string Phase, string Probe), (string, string?)>();

        foreach (var (probe, fn) in probes)
        {
            observed[("live", probe)] = await UntilOk(ctx, fn);
        }

        // The user goes in the order IAM requires: its key, its policy, then the user itself.
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId });
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = Policy });
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });
        await WaitStreak(ctx, () => UserGone(iam, userName), "GetUser answering NoSuchEntity");
        // The deletion reaches the session once its credential is refused as invalid, if it is.
        observed[("deleted", "read_identity_grant")] = await UntilRefused(ctx, probes["read_identity_grant"]);

        foreach (var (probe, fn) in probes)
        {
            if (probe != "read_identity_grant")
            {
                observed[("deleted", probe)] = await Outcome(ctx, fn, retryFresh: false);
            }
        }

        var policy = JsonNode.Parse((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes["Policy"]);
        var stored = Shape(policy!["Statement"]![0]!["Principal"]!["AWS"], userArn);

        var actions = new Dictionary<string, string> { ["send_user_grant"] = "sendmessage", ["read_identity_grant"] = "getqueueattributes" };
        var want = new Dictionary<(string Phase, string Probe), (string, string?)>();

        foreach (var ((phase, probe), expected) in Expected)
        {
            if (expected == "ok")
            {
                want[(phase, probe)] = ("OK", null);
            }
            else if (expected == "invalid-token")
            {
                want[(phase, probe)] = InvalidToken;
            }
            else
            {
                want[(phase, probe)] = ("AccessDenied", Denied(userArn, actions[probe], queueArn));
            }
        }

        var got = want.Keys.ToDictionary(k => k, k => observed.GetValueOrDefault(k));
        // Only the mismatches, with the account abbreviated, so every one fits the report.
        var wrong = want.Keys.Where(k => got[k] != want[k]).Select(k => $"{Py.Repr(k)}: got {Py.Repr(got[k])}").ToList();

        if (stored != ExpectedStored)
        {
            wrong.Add($"stored principals {Py.Repr(stored)}");
        }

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
    /// SQS's AccessDenied text when no policy allows the action for the caller.
    /// </summary>
    private static string Denied(string caller, string action, string resource)
    {
        return $"User: {caller} is not authorized to perform: sqs:{action} on resource: {resource} because no identity-based policy allows the sqs:{action} action";
    }

    /// <summary>
    /// A stored Principal by kind: the user ARN, a user's unique id, or something else.
    /// </summary>
    private static string Shape(JsonNode? principal, string userArn)
    {
        if (Py.Equal(principal, userArn))
        {
            return "user-arn";
        }

        if (Py.IsString(principal) && Py.FullMatch(@"AIDA[A-Z0-9]{16,}", principal!.GetValue<string>()).Success)
        {
            return "unique-id";
        }

        return $"other:{principal?.GetValueKind()}";
    }

    private static async Task<bool> UserGone(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
            await iam.GetUserAsync(new GetUserRequest { UserName = name });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode == "NoSuchEntity")
            {
                return true;
            }

            throw;
        }

        return false;
    }

    private static async Task Send(AmazonSQSClient client, string url)
    {
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        await client.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "probe" });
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
    /// ("OK", None) on success, else (code, message); with retry_fresh, propagating credentials are retried
    /// within a bound (not once the credential is known refused).
    /// </summary>
    private static async Task<(string, string?)> Outcome(FidelityContext ctx, Func<Task> fn, bool retryFresh = true)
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

                if (retryFresh && FreshCredentialCodes.Contains(err.ErrorCode) && FidelityTime.Monotonic() < deadline)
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
    /// The outcome of fn once it succeeds, retrying AccessDenied while policies apply.
    /// </summary>
    private static async Task<(string, string?)> UntilOk(FidelityContext ctx, Func<Task> fn)
    {
        var deadline = FidelityTime.Monotonic() + Limit(ctx, WaitS);

        while (true)
        {
            var got = await Outcome(ctx, fn);

            if (got.Item1 != "AccessDenied" || FidelityTime.Monotonic() >= deadline)
            {
                return got;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// fn's outcome once STS no longer honours the deleted identity's credential, polled with a backoff
    /// from 2 s for up to cap_s: how long the credential keeps working is observed, not assumed.
    /// </summary>
    private static async Task<(string, string?)> UntilRefused(FidelityContext ctx, Func<Task> fn, double capS = 600.0)
    {
        var deadline = FidelityTime.Monotonic() + Limit(ctx, capS);
        var delay = 2.0;

        while (true)
        {
            var got = await Outcome(ctx, fn);

            if (got.Item1 == InvalidToken.Item1 || FidelityTime.Monotonic() >= deadline)
            {
                return got;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 20.0);
        }
    }

    /// <summary>
    /// Return once probe() holds several times in a row; fail naming what never held.
    /// </summary>
    private static async Task WaitStreak(FidelityContext ctx, Func<Task<bool>> probe, string what)
    {
        var deadline = FidelityTime.Monotonic() + Limit(ctx, WaitS);
        var run = 0;

        while (true)
        {
            run = await probe() ? run + 1 : 0;

            if (run >= Streak)
            {
                return;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{what}: not observed within {WaitS}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// GetSessionToken credentials, retrying while the user's new key is not yet accepted.
    /// </summary>
    private static async Task<AWSCredentials> SessionToken(FidelityContext ctx, AWSCredentials longTerm)
    {
        var sts = ctx.StsClient(credentials: longTerm);
        var deadline = FidelityTime.Monotonic() + Limit(ctx, 90.0);

        Credentials c = default!;
        while (true)
        {
            try
            {
                c = (await sts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 3600 })).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                var retry = ((string[])[.. FreshCredentialCodes, "AccessDenied"]).Contains(exc.ErrorCode);

                if (!retry || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        return c;
    }

    /// <summary>
    /// SetQueueAttributes(Policy), retrying only the refusal SQS gives while a principal the policy names
    /// has just been created and is not yet known to it (bounded).
    /// </summary>
    private static async Task PutQueuePolicy(FidelityContext ctx, AmazonSQSClient sqs, string url, JsonNode? doc)
    {
        var deadline = FidelityTime.Monotonic() + Limit(ctx, 90.0);

        while (true)
        {
            try
            {
                await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
                {
                    QueueUrl = url,
                    Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(doc) },
                });
                return;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "InvalidAttributeValue" || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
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
