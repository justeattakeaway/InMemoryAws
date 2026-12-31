// Translated from behavioral/iam/check_principal_arn_of_a_role_under_a_path_in_trust_and_resource_conditions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.principal-arn-of-a-role-under-a-path-in-trust-and-resource-conditions</summary>
[Category("AwsEvaluationSuite")]
public sealed class PrincipalArnOfARoleUnderAPathInTrustAndResourceConditions
{
    private const string Check = "principal-arn-of-a-role-under-a-path-in-trust-and-resource-conditions";

    private const int PaceS = 2;
    private const int Streak = 3;
    private const double WaitS = 180.0;
    private const double AssumeS = 60.0;
    private const string Path = "/sim2real/behav/";
    private static readonly string[] Sessions = ["alpha", "beta"];

    // AssumeRole per target trust policy and session name: "OK" or "denied".
    private static readonly Dictionary<(string, string), string> ExpectedAssume = new Dictionary<(string, string), string>
    {
        [("principal-arn-with-path", "alpha")] = "OK",
        [("principal-arn-without-path", "alpha")] = "denied",
        [("principal-with-path-session-alpha", "alpha")] = "OK",
        [("principal-with-path-session-alpha", "beta")] = "denied",
    };
    // CreateRole naming the caller in Principal by its ARN without the path: "OK" or refused.
    private const string ExpectedPathlessPrincipal = "MalformedPolicyDocument";
    // Queue reads under Deny statements conditioned on aws:PrincipalArn: "OK" or "explicit".
    private static readonly Dictionary<string, string> ExpectedQueue = new Dictionary<string, string>
    {
        ["with-path"] = "explicit",
        ["without-path"] = "OK",
    };

    // AWS may append where to read a denial's full authorization details; the decision's own wording
    // ends before that suffix, which carries a per-request id.
    private static readonly Regex Details = new Regex(@"\. Go to https://\S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \S+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// aws:PrincipalArn of a session of a role under a path is the role ARN with its path. Trust conditions
    /// on it and on sts:RoleSessionName, and a queue-policy Deny on it, decide so. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_condition-keys.html#condition-keys-principalarn
    /// </summary>
    [Test]
    [DisplayName("iam.principal-arn-of-a-role-under-a-path-in-trust-and-resource-conditions")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "SQS does not apply the caller's IAM policies: nor does a queue policy's Deny see the role or session calling")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var account = ctx.Account;
        var iam = ctx.Iam;
        var sqs = ctx.Sqs;
        var root = $"arn:aws:iam::{account}:root";

        var queueName = FidelityContext.UniqueName("sim2real-behav-patharn-");
        string url = (await Paced(() => sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queueName,
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        }))).QueueUrl;
        ctx.OnCleanup(Teardown(
            () => Paced(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url })),
            "AWS.SimpleQueueService.NonExistentQueue"));
        var queueArn = $"arn:aws:sqs:{ctx.Region}:{account}:{queueName}";

        var callerName = FidelityContext.UniqueName("sim2real-behav-patharn-caller-");
        var callerArn = await CreateRole(ctx, iam, callerName, Trust(new Dictionary<string, string> { ["AWS"] = root }), Path);
        Ensure(callerArn == $"arn:aws:iam::{account}:role{Path}{callerName}", callerArn);
        var pathless = $"arn:aws:iam::{account}:role/{callerName}";
        List<string> reads = ["sqs:GetQueueAttributes", "sqs:ListQueueTags", "sqs:ListDeadLetterSourceQueues"];
        await Paced(() => iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = callerName,
            PolicyName = "allow",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:AssumeRole", ["Resource"] = "*" },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = ToJson(reads), ["Resource"] = queueArn }),
            }),
        }));
        ctx.OnCleanup(Teardown(
            () => Paced(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = callerName, PolicyName = "allow" })),
            "NoSuchEntity"));

        JsonNode? Condition(string key, string value)
        {
            return new JsonObject { ["StringEquals"] = new JsonObject { [key] = value } };
        }

        var targets = new Dictionary<string, JsonNode?>
        {
            ["principal-arn-with-path"] = Trust(new Dictionary<string, string> { ["AWS"] = root }, Condition("aws:PrincipalArn", callerArn)),
            ["principal-arn-without-path"] = Trust(new Dictionary<string, string> { ["AWS"] = root }, Condition("aws:PrincipalArn", pathless)),
            ["principal-with-path-session-alpha"] = Trust(
                new Dictionary<string, string> { ["AWS"] = callerArn },
                Condition("sts:RoleSessionName", "alpha")),
        };

        var targetArns = new Dictionary<string, string>();
        foreach (var (label, doc) in targets)
        {
            targetArns[label] = await CreateRole(ctx, iam, FidelityContext.UniqueName("sim2real-behav-patharn-t-"), doc?.DeepClone());
        }

        var observed = new Dictionary<string, (string Code, string? Message)>();

        try
        {
            await CreateRole(
                ctx,
                iam,
                FidelityContext.UniqueName("sim2real-behav-patharn-np-"),
                Trust(new Dictionary<string, string> { ["AWS"] = pathless }));
            observed["pathless-principal"] = ("OK", null);
        }
        catch (AmazonServiceException exc)
        {
            observed["pathless-principal"] = (exc.ErrorCode, null);
        }

        var sessions = new Dictionary<string, AmazonSecurityTokenServiceClient>();

        foreach (var session in Sessions)
        {
            var (creds, refusal) = await Assume(ctx, ctx.Sts, callerArn, session, AssumeS);
            Ensure(creds is not null, $"the caller role was never assumable: {Py.Repr(refusal)}");
            sessions[session] = ctx.StsClient(credentials: creds);
        }

        foreach (var (label, session) in ExpectedAssume.Keys)
        {
            var (got, refusal) = await Assume(ctx, sessions[session], targetArns[label], session, AssumeS);
            observed[$"{label}/{session}"] = got is not null ? ("OK", null) : refusal!.Value;
        }

        await Paced(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string>
            {
                ["Policy"] = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(
                        new JsonObject
                        {
                            ["Sid"] = "Control",
                            ["Effect"] = "Deny",
                            ["Principal"] = new JsonObject { ["AWS"] = callerArn },
                            ["Action"] = "sqs:ListDeadLetterSourceQueues",
                            ["Resource"] = queueArn,
                        },
                        new JsonObject
                        {
                            ["Sid"] = "WithPath",
                            ["Effect"] = "Deny",
                            ["Principal"] = "*",
                            ["Action"] = "sqs:GetQueueAttributes",
                            ["Resource"] = queueArn,
                            ["Condition"] = Condition("aws:PrincipalArn", callerArn),
                        },
                        new JsonObject
                        {
                            ["Sid"] = "WithoutPath",
                            ["Effect"] = "Deny",
                            ["Principal"] = "*",
                            ["Action"] = "sqs:ListQueueTags",
                            ["Resource"] = queueArn,
                            ["Condition"] = Condition("aws:PrincipalArn", pathless),
                        }),
                }),
            },
        }));
        var (queueCreds, _) = await Assume(ctx, ctx.Sts, callerArn, "alpha", AssumeS);
        var client = ctx.Client(credentials: queueCreds);
        await Await(
            ctx,
            async () => (await Outcome(() => client.ListDeadLetterSourceQueuesAsync(new ListDeadLetterSourceQueuesRequest { QueueUrl = url }))).Item1 == "AccessDenied",
            "the queue policy's control Deny in effect");
        var sessionArn = $"arn:aws:sts::{account}:assumed-role/{callerName}/alpha";
        observed["with-path"] = await Settled(
            ctx,
            () => Outcome(() => client.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })));
        observed["without-path"] = await Settled(
            ctx,
            () => Outcome(() => client.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = url })));

        var want = new Dictionary<string, (string Code, string? Message)> { ["pathless-principal"] = (ExpectedPathlessPrincipal, null) };

        foreach (var ((label, session), verdict) in ExpectedAssume)
        {
            var caller = $"arn:aws:sts::{account}:assumed-role/{callerName}/{session}";
            want[$"{label}/{session}"] = verdict == "OK"
                ? ("OK", null)
                : ("AccessDenied", $"User: {caller} is not authorized to perform: sts:AssumeRole on resource: {targetArns[label]}");
        }

        foreach (var (label, action) in new[] { ("with-path", "getqueueattributes"), ("without-path", "listqueuetags") })
        {
            want[label] = ExpectedQueue[label] == "OK"
                ? ("OK", null)
                : ("AccessDenied", $"User: {sessionArn} is not authorized to perform: sqs:{action} on resource: {queueArn} with an explicit deny in a resource-based policy");
        }

        // Only the mismatches, with the account abbreviated, so every one fits the report.
        var wrong = want.Keys.Where(k => observed[k] != want[k]).Select(k => $"{k}: got {Py.Repr(observed[k])}").ToList();
        Ensure(wrong.Count == 0, string.Join("; ", wrong).Replace(account, "<account>", StringComparison.Ordinal));
    }

    /// <summary>
    /// A denial message without the per-request authorization-details suffix.
    /// </summary>
    private static string? Plain(string? message)
    {
        return !string.IsNullOrEmpty(message) ? Details.Replace(message, "") : message;
    }

    private static JsonNode? Trust(Dictionary<string, string> principal, JsonNode? condition = null)
    {
        JsonNode? statement = new JsonObject { ["Effect"] = "Allow", ["Principal"] = ToJson(principal), ["Action"] = "sts:AssumeRole" };

        if (Truthy(condition))
        {
            statement!["Condition"] = condition?.DeepClone();
        }

        return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)statement?.DeepClone()) };
    }

    /// <summary>
    /// A mutating call, spaced from the previous one.
    /// </summary>
    private static async Task<T> Paced<T>(Func<Task<T>> call)
    {
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        return await call();
    }

    private static double Deadline(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        var span = left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 10.0));
        return FidelityTime.Monotonic() + span;
    }

    private static async Task<(string, string?)> Outcome(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            return (err.ErrorCode, Plain(err.Message));
        }

        return ("OK", null);
    }

    private static async Task Await(FidelityContext ctx, Func<Task<bool>> ready, string what)
    {
        var end = Deadline(ctx, WaitS);

        while (!(await ready()))
        {
            if (FidelityTime.Monotonic() >= end)
            {
                throw Fail($"{what}: not reached within {WaitS}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// The outcome `probe` gives on several consecutive reads.
    /// </summary>
    private static async Task<T> Settled<T>(FidelityContext ctx, Func<Task<T>> probe)
    {
        var end = Deadline(ctx, WaitS);
        List<T> seen = [];

        while (true)
        {
            seen.Add(await probe());

            if (seen.Count >= Streak && seen.TakeLast(Streak).Distinct().Count() == 1)
            {
                return seen[^1];
            }

            if (FidelityTime.Monotonic() >= end)
            {
                throw Fail($"no stable outcome within {WaitS}s; reads {Py.Repr(seen.TakeLast(8).ToList())}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static async Task<string> CreateRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string name, JsonNode? trust, string path = "/")
    {
        string arn = (await Paced(() => iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            Path = path,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        }))).Role.Arn;
        ctx.OnCleanup(Teardown(() => Paced(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name })), "NoSuchEntity"));
        return arn;
    }

    /// <summary>
    /// Session credentials, or the (code, message) of an AccessDenied that outlasts `cap_s`. A new role or
    /// trust policy propagates for a while, so AccessDenied is read again until then.
    /// </summary>
    private static async Task<(AWSCredentials? Credentials, (string Code, string? Message)? Refusal)> Assume(FidelityContext ctx, AmazonSecurityTokenServiceClient sts, string roleArn, string session, double capS)
    {
        var end = Deadline(ctx, capS);

        while (true)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));

            Credentials got = default!;
            try
            {
                got = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = session })).Credentials;
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (err.ErrorCode != "AccessDenied" || FidelityTime.Monotonic() >= end)
                {
                    return (null, (err.ErrorCode, Plain(err.Message)));
                }

                continue;
            }

            return (got, null);
        }
    }
}
