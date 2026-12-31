// Translated from behavioral/iam/check_session_of_a_deleted_role_against_resource_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.session-of-a-deleted-role-against-resource-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class SessionOfADeletedRoleAgainstResourcePolicies
{
    private const string Check = "session-of-a-deleted-role-against-resource-policies";

    private const string OldSession = "sim2real-behav-old";
    private const string NewSession = "sim2real-behav-new";
    private const int PaceS = 2;
    private const double WaitS = 120.0;
    private const int Streak = 3;
    private static readonly HashSet<string> FreshCredentialCodes = new()
    {
        "InvalidClientTokenId",
        "SignatureDoesNotMatch",
    };

    // What AWS answers, per phase and probe: "ok", or "denied" for an AccessDenied whose
    // message the check builds from the caller and the queue. Probes: who (old session of the deleted
    // role, or a new session of the recreated one) and what (SendMessage to the queue whose policy
    // names the session ARN or the role ARN; GetQueueAttributes, granted only by the role's policy).
    // A deleted identity's session credential, once the deletion reaches STS and the services.
    private static readonly (string, string) InvalidToken = ("InvalidClientTokenId", "The security token included in the request is invalid.");
    private static readonly Dictionary<(string, string, string), string> Expected = new Dictionary<(string, string, string), string>
    {
        [("live", "old", "identity")] = "ok",
        [("live", "old", "send_session_grant")] = "ok",
        [("live", "old", "send_role_grant")] = "ok",
        [("live", "old", "read_identity_grant")] = "ok",
        [("deleted", "old", "identity")] = "invalid-token",
        [("deleted", "old", "send_session_grant")] = "invalid-token",
        [("deleted", "old", "send_role_grant")] = "invalid-token",
        [("deleted", "old", "read_identity_grant")] = "invalid-token",
        [("recreated", "old", "send_session_grant")] = "invalid-token",
        [("recreated", "old", "send_role_grant")] = "invalid-token",
        [("recreated", "old", "read_identity_grant")] = "invalid-token",
        [("recreated", "new", "send_role_grant")] = "denied",
        [("recreated", "new", "read_identity_grant")] = "ok",
    };
    // How the role grant's Principal reads back once the role is gone: its unique id, not its ARN.
    private static readonly Dictionary<string, string> ExpectedStored = new Dictionary<string, string>
    {
        ["session_grant"] = "<role-id>:" + OldSession,
        ["role_grant"] = "<role-id>",
    };

    // AWS may append where to read a denial's full authorization details; the decision's own wording
    // ends before that suffix, which carries a per-request id.
    private static readonly Regex Details = new Regex(@"\. Go to https://\S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \S+$", RegexOptions.CultureInvariant);

    private const string Policy = "sim2real-behav-delrole-policy";

    /// <summary>
    /// Once its role is deleted, a session's credential is refused as an invalid token by STS and SQS
    /// alike, whatever a queue policy names, even after a role of the same name is recreated, and policies
    /// naming the session or the role are rewritten to the role's unique id. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_elements_principal.html
    /// </summary>
    [Test]
    [DisplayName("iam.session-of-a-deleted-role-against-resource-policies")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "SQS does not apply the caller's IAM policies: nor does it refuse the sessions of a deleted role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var account = ctx.Account;
        var region = ctx.Region;
        var iam = ctx.Iam;
        var sqs = ctx.Sqs;

        var queues = new Dictionary<string, (string Url, string Arn)>();

        foreach (var grant in new[] { "session_grant", "role_grant" })
        {
            var name = FidelityContext.UniqueName("sim2real-behav-delrole-");
            // pacing between mutating calls
            await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
            var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
            {
                QueueName = name,
                Tags = new Dictionary<string, string> { ["sim2real"] = Check },
            })).QueueUrl;
            ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), "AWS.SimpleQueueService.NonExistentQueue"));
            queues[grant] = (url, $"arn:aws:sqs:{region}:{account}:{name}");
        }

        var roleName = FidelityContext.UniqueName("sim2real-behav-delrole-role-");
        var roleArn = $"arn:aws:iam::{account}:role/{roleName}";
        await MakeRole(ctx, iam, account, roleName, queues["session_grant"].Arn);
        var oldCreds = await Session(ctx, roleArn, OldSession);
        var old = ctx.Client(credentials: oldCreds);
        var oldSts = ctx.StsClient(credentials: oldCreds);
        var oldArn = $"arn:aws:sts::{account}:assumed-role/{roleName}/{OldSession}";

        foreach (var (grant, principal) in new[] { ("session_grant", oldArn), ("role_grant", roleArn) })
        {
            var (url, arn) = queues[grant];
            JsonNode? doc = new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = principal },
                    ["Action"] = "sqs:SendMessage",
                    ["Resource"] = arn,
                }),
            };
            // pacing between mutating calls
            await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
            await PutQueuePolicy(ctx, sqs, url, doc?.DeepClone());
        }

        Dictionary<string, Func<Task>> Probes(AmazonSQSClient client, AmazonSecurityTokenServiceClient? stsClient = null)
        {
            var outValue = new Dictionary<string, Func<Task>>();

            if (stsClient is not null)
            {
                outValue["identity"] = () => stsClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            }

            foreach (var grant in new[] { "session_grant", "role_grant" })
            {
                outValue[$"send_{grant}"] = () => Send(client, queues[grant].Url);
            }

            outValue["read_identity_grant"] = () => client.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = queues["session_grant"].Url,
                AttributeNames = ["QueueArn"],
            });
            return outValue;
        }

        var observed = new Dictionary<(string Phase, string Who, string Probe), (string, string?)>();
        // Live: every grant works; the queue policies take up to a minute to apply.
        foreach (var (probe, fn) in Probes(old, oldSts))
        {
            observed[("live", "old", probe)] = await UntilOk(ctx, fn);
        }

        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = Policy });
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        await WaitGone(ctx, iam, roleName);
        // The deletion reaches the session once its credential is refused as invalid, if it is.
        observed[("deleted", "old", "read_identity_grant")] = await UntilRefused(ctx, Probes(old)["read_identity_grant"]);

        foreach (var (probe, fn) in Probes(old, oldSts))
        {
            if (probe != "read_identity_grant")
            {
                observed[("deleted", "old", probe)] = await Outcome(ctx, fn, retryFresh: false);
            }
        }

        var stored = new Dictionary<string, string>();

        foreach (var grant in new[] { "session_grant", "role_grant" })
        {
            var policy = JsonNode.Parse((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queues[grant].Url, AttributeNames = ["Policy"] })).Attributes["Policy"]);
            JsonNode? principal = policy!["Statement"]![0]!["Principal"]!["AWS"];
            stored[grant] = Shape(principal?.DeepClone(), roleArn, oldArn);
        }

        // Recreated: a role of the same name and policy; the old session's answers, and a new session's.
        await MakeRole(ctx, iam, account, roleName, queues["session_grant"].Arn);
        var newValue = ctx.Client(credentials: await Session(ctx, roleArn, NewSession));
        await UntilOk(ctx, Probes(newValue)["read_identity_grant"]);

        foreach (var (probe, fn) in Probes(old))
        {
            observed[("recreated", "old", probe)] = await Outcome(ctx, fn, retryFresh: false);
        }

        foreach (var probe in new[] { "send_role_grant", "read_identity_grant" })
        {
            observed[("recreated", "new", probe)] = await Outcome(ctx, Probes(newValue)[probe]);
        }

        var newArn = $"arn:aws:sts::{account}:assumed-role/{roleName}/{NewSession}";
        var callers = new Dictionary<string, string> { ["old"] = oldArn, ["new"] = newArn };
        var targets = new Dictionary<string, (string Action, string Resource)>
        {
            ["send_session_grant"] = ("sendmessage", queues["session_grant"].Arn),
            ["send_role_grant"] = ("sendmessage", queues["role_grant"].Arn),
            ["read_identity_grant"] = ("getqueueattributes", queues["session_grant"].Arn),
        };
        var want = new Dictionary<(string Phase, string Who, string Probe), (string, string?)>();

        foreach (var ((phase, who, probe), expected) in Expected)
        {
            if (expected == "ok")
            {
                want[(phase, who, probe)] = ("OK", null);
            }
            else if (expected == "invalid-token")
            {
                want[(phase, who, probe)] = InvalidToken;
            }
            else
            {
                var (action, resource) = targets[probe];
                want[(phase, who, probe)] = ("AccessDenied", Denied(callers[who], action, resource));
            }
        }

        var got = want.Keys.ToDictionary(k => k, k => observed.GetValueOrDefault(k));
        // Only the mismatches, with the account abbreviated, so every one fits the report.
        var wrong = want.Keys.Where(k => got[k] != want[k]).Select(k => $"{Py.Repr(k)}: got {Py.Repr(got[k])}").ToList();

        if (!Py.Equal(stored, ExpectedStored))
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
    /// A stored Principal with the role's ARN, the session's ARN and a role id abbreviated.
    /// </summary>
    private static string Shape(JsonNode? principal, string roleArn, string sessionArn)
    {
        var text = $"{principal}".Replace(sessionArn, "<session-arn>", StringComparison.Ordinal).Replace(roleArn, "<role-arn>", StringComparison.Ordinal);
        return Regex.Replace(text, @"AROA[A-Z0-9]{16,}", "<role-id>");
    }

    /// <summary>
    /// A role the account may assume whose only grant is GetQueueAttributes on one queue.
    /// </summary>
    private static async Task MakeRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string account, string name, string readArn)
    {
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
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
        JsonNode? grant = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sqs:GetQueueAttributes", ["Resource"] = readArn }),
        };
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = name, PolicyName = Policy, PolicyDocument = Dumps(grant) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = Policy }),
            "NoSuchEntity"));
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
    /// ("OK", None) when fn succeeds, else (code, message); with retry_fresh, a code of credentials still
    /// propagating is retried within a bound (not once the credential is known refused).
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
    /// fn's outcome once it succeeds, retrying AccessDenied while policies apply.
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

        while (run < Streak)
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

    private static async Task WaitGone(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string name)
    {
        async Task<bool> Gone()
        {
            try
            {
                await iam.GetRoleAsync(new GetRoleRequest { RoleName = name });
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

        await WaitStreak(ctx, Gone, "GetRole answering NoSuchEntity for the deleted role");
    }

    /// <summary>
    /// Credentials of a session of role_arn, retrying while a new role is not yet assumable.
    /// </summary>
    private static async Task<AWSCredentials> Session(FidelityContext ctx, string roleArn, string sessionName)
    {
        var sts = ctx.Sts;
        var deadline = FidelityTime.Monotonic() + Limit(ctx, 90.0);

        Credentials c = default!;
        while (true)
        {
            try
            {
                c = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName })).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || FidelityTime.Monotonic() >= deadline)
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
