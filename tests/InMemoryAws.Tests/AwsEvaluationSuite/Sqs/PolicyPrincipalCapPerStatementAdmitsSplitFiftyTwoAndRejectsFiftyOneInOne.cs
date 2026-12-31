// Translated from behavioral/sqs/check_policy_principal_cap_per_statement_admits_split_fifty_two_and_rejects_fifty_one_in_one.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.policy-principal-cap-per-statement-admits-split-fifty-two-and-rejects-fifty-one-in-one</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyPrincipalCapPerStatementAdmitsSplitFiftyTwoAndRejectsFiftyOneInOne
{
    private const string Check = "policy-principal-cap-per-statement-admits-split-fifty-two-and-rejects-fifty-one-in-one";

    private const string QueueGone = "AWS.SimpleQueueService.NonExistentQueue";
    private const string Unresolved = "Invalid value for the parameter Policy.";
    private const int Total = 52;
    private const int Half = 26;

    /// <summary>
    /// The 50-principal policy limit is counted per statement: 52 role sessions split 26 and 26 over two
    /// statements are stored and the 52nd sender is admitted, while 51 of them in one statement are refused
    /// with InvalidAttributeValue and the stored split policy stays in force.
    /// </summary>
    [Test]
    [DisplayName("sqs.policy-principal-cap-per-statement-admits-split-fifty-two-and-rejects-fifty-one-in-one")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var role = FidelityContext.UniqueName("sim2real-behav-prinsplit-");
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
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        Ensure(
            Py.FullMatch($@"arn:aws[a-z-]*:iam::{ctx.Account}:role/{Regex.Escape(role)}", roleArn).Success,
            $"CreateRole returned an ARN of unexpected form: {Py.Repr(roleArn)}");
        var partition = roleArn.Split(":").ToList()[1];

        var name = FidelityContext.UniqueName("sim2real-behav-prinsplit-q-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];
        Ensure(queueArn == $"arn:{partition}:sqs:{ctx.Region}:{ctx.Account}:{name}", $"the new queue reports ARN {Py.Repr(queueArn)}");

        var sessions = Enumerable.Range(0, Total).Select(i => $"arn:{partition}:sts::{ctx.Account}:assumed-role/{role}/caller-{i:D2}").ToList();
        var split = Document(queueArn, [sessions.Take(Half).ToList(), sessions.Skip(Half).ToList()]);
        await Bounded(
            ctx,
            () => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
            {
                QueueUrl = url,
                Attributes = new Dictionary<string, string> { ["Policy"] = split },
            }),
            ["InvalidAttributeValue"],
            Unresolved);
        JsonNode? expected = new JsonObject
        {
            ["Senders0"] = ToJson(sessions.Take(Half).ToList().Order(StringComparer.Ordinal).ToList()),
            ["Senders1"] = ToJson(sessions.Skip(Half).ToList().Order(StringComparer.Ordinal).ToList()),
        };
        var stored = await StoredOnce(ctx, sqs, url, expected?.DeepClone());
        Ensure(Py.Equal(stored, expected), $"the two-statement policy of {Total} principals was stored as {Py.Repr(stored)}");

        // The last session sits past the fiftieth principal of the policy; it is admitted only if
        // the second statement is enforced in full.
        Credentials last = (await Bounded(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = $"caller-{Total - 1:D2}" }),
            ["AccessDenied"])).Credentials;
        var asLast = ctx.Client(credentials: last);
        var body = $"from-session-{Total - 1}";
        // A new session token can be refused as invalid until it reaches SQS, and the new grant as
        // denied until the policy has propagated.
        var sent = await Bounded(
            ctx,
            () => asLast.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body }),
            ["AccessDenied", "InvalidClientTokenId"]);
        Ensure(
            Py.FullMatch(@"[0-9a-f-]{36}", (sent.MessageId ?? "")).Success,
            $"SendMessage by the last session returned no message id: {Py.Repr(sent)}");
        List<Message> got = [];
        // a long poll may still come back empty; three bound the wait
        foreach (var _ in Enumerable.Range(0, 3))
        {
            got = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 1,
                WaitTimeSeconds = 20,
                VisibilityTimeout = 120,
            })).Messages ?? []);

            if (got.Count > 0)
            {
                break;
            }
        }

        Ensure(
            (got.Select(m => m.Body).ToList()).SequenceEqual([body]),
            $"the owner received {Py.Repr(got.Select(m => m.Body).ToList())}, expected the session's message");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = got[0].ReceiptHandle });

        var merged = Document(queueArn, [sessions.Take(51).ToList()]);
        var (code, message) = await Refused(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = merged },
        }));
        Ensure(
            (code, message) == ("InvalidAttributeValue", "Invalid value for the parameter 51 principals were found in a statement from the submitted policy, max allowed is 50."),
            $"51 principals in one statement were answered with {Py.Repr((code, message))}");
        var kept = await Stored(sqs, url);
        Ensure(Py.Equal(kept, expected), $"the refused policy changed the stored one to {Py.Repr(kept)}");

        var atCap = Document(queueArn, [sessions.Take(50).ToList()]);
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = atCap },
        });
        var capped = await StoredOnce(
            ctx,
            sqs,
            url,
            new JsonObject { ["Senders0"] = ToJson(sessions.Take(50).ToList().Order(StringComparer.Ordinal).ToList()) });
        Ensure(
            Py.Equal(capped, new JsonObject { ["Senders0"] = ToJson(sessions.Take(50).ToList().Order(StringComparer.Ordinal).ToList()) }),
            $"a single statement of exactly 50 principals was stored as {Py.Repr(capped)}");
    }

    /// <summary>
    /// `(code, message)` of the ClientError `call` raises; an accepted call fails the check.
    /// </summary>
    private static Task<(string Code, string Message)> Refused<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, answer => $"expected a refusal, the call was accepted: {Py.Repr(answer)}");

    /// <summary>
    /// `call()`, repeated with backoff only while it fails with one of `codes` (and `message`) because a
    /// role or session created moments ago has not reached the service yet.
    /// </summary>
    private static async Task<T> Bounded<T>(FidelityContext ctx, Func<Task<T>> call, string[] codes, string? message = null)
    {
        var pause = 1.0;
        var attempt = 0;

        while (true)
        {
            attempt += 1;

            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (!codes.Contains(err.ErrorCode) || (message is not null && err.Message != message))
                {
                    throw;
                }

                double? left = ctx.TimeLeftSeconds;
                left = left ?? 900.0;

                if (attempt >= 9 || left < pause + 45)
                {
                    throw Fail($"still refused once the role had time to propagate: {Py.Repr(err)}");
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
                pause = Math.Min(pause * 2, 16.0);
            }
        }
    }

    /// <summary>
    /// A queue policy with one SendMessage statement per principal group.
    /// </summary>
    private static string Document(string queueArn, List<List<string>> groups)
    {
        List<JsonNode?> statements = (groups.Select((x, i) => (i, x))).Select(pair => (JsonNode?)new JsonObject
        {
            ["Sid"] = $"Senders{pair.Item1}",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = ToJson(pair.Item2) },
            ["Action"] = "sqs:SendMessage",
            ["Resource"] = queueArn,
        }).ToList();
        return Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = ToJson(statements) });
    }

    /// <summary>
    /// Each stored statement's Sid mapped to its sorted principal list.
    /// </summary>
    private static async Task<JsonNode?> Stored(AmazonSQSClient sqs, string url)
    {
        var raw = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes ?? []);
        var doc = JsonNode.Parse(raw["Policy"]);
        JsonNode? outValue = new JsonObject();

        foreach (var statement in doc!["Statement"]!.AsArray())
        {
            JsonNode? principals = statement!["Principal"]!["AWS"];
            outValue![statement!["Sid"]!.GetValue<string>()] = ToJson(
                (principals is JsonArray list ? list.Select(x => x!.GetValue<string>()) : [principals!.GetValue<string>()]).Order(StringComparer.Ordinal).ToList());
        }

        return outValue;
    }

    /// <summary>
    /// The stored statements, re-read until they equal `want`: a new Policy may reach every reader up to a
    /// minute after SetQueueAttributes returns.
    /// </summary>
    private static async Task<JsonNode?> StoredOnce(FidelityContext ctx, AmazonSQSClient sqs, string url, JsonNode? want)
    {
        double? left = ctx.TimeLeftSeconds;
        left = left ?? 900.0;
        var deadline = FidelityTime.Monotonic() + Math.Max(5.0, Math.Min(90.0, left!.Value - 60));

        while (true)
        {
            var seen = await Stored(sqs, url);

            if (Py.Equal(seen, want) || FidelityTime.Monotonic() > deadline)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
