// Translated from behavioral/sqs/check_queue_policy_org_perimeter_and_principal_is_aws_service_conditions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using SnsTag = Amazon.SimpleNotificationService.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.queue-policy-org-perimeter-and-principal-is-aws-service-conditions</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueuePolicyOrgPerimeterAndPrincipalIsAwsServiceConditions
{
    private const string Check = "queue-policy-org-perimeter-and-principal-is-aws-service-conditions";

    private const string Session = "sim2real-behav-orgperim";
    private const int PaceS = 2;
    private const double PollS = 180.0;
    private const int Streak = 3;
    private static readonly HashSet<string> Propagation = (new HashSet<string> { "InvalidClientTokenId", "SignatureDoesNotMatch" }).ToHashSet();
    private static readonly string[] Sentinels = ["sqs:GetQueueAttributes", "sqs:ListQueueTags"];
    private const string ForeignOrg = "o-aaaaaaaaaa";

    // (variant, the Deny statement's condition on sqs:SendMessage, the role's expected outcome,
    // whether a topic delivery is published under it)
    private static readonly List<(string, JsonNode?, string, bool)> Variants = 
    [
        ("same-org", new JsonObject { ["StringNotEquals"] = new JsonObject { ["aws:PrincipalOrgID"] = "${aws:ResourceOrgID}" } }, "allowed", false),
        ("foreign-org", new JsonObject { ["StringNotEquals"] = new JsonObject { ["aws:PrincipalOrgID"] = ForeignOrg } }, "explicit", false),
        ("not-a-service", new JsonObject { ["Bool"] = new JsonObject { ["aws:PrincipalIsAWSService"] = "false" } }, "explicit", true),
    ];

    // AWS may append where to read a denial's full authorization details; the decision's own wording
    // ends before that suffix, which carries a per-request id.
    private static readonly Regex Details = new Regex(@"\. Go to https://\S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \S+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// A queue policy Deny unless aws:PrincipalOrgID equals ${aws:ResourceOrgID} admits a role of the
    /// queue's own organization, one naming another org refuses it, and a Deny on aws:PrincipalIsAWSService
    /// false refuses the role but not an SNS delivery. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_condition-keys.html
    /// </summary>
    [Test]
    [DisplayName("sqs.queue-policy-org-perimeter-and-principal-is-aws-service-conditions")]
    [KnownFidelityGap(FidelityGap.Other, "The cloud's account is in no AWS organization, so aws:PrincipalOrgID and aws:ResourceOrgID have no value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        // The waits the check makes between its calls alone take more than the runner's 60 seconds.
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var account = ctx.Account;
        var region = ctx.Region;
        var sqs = ctx.Sqs;
        var sns = ctx.Sns;
        var iam = ctx.Iam;

        var queueName = FidelityContext.UniqueName("sim2real-behav-orgperim-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queueName,
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), "AWS.SimpleQueueService.NonExistentQueue"));
        var queueArn = $"arn:aws:sqs:{region}:{account}:{queueName}";

        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-orgperim-topic-"),
            Tags = [new SnsTag { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        var sub = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn,
            Protocol = "sqs",
            Endpoint = queueArn,
            Attributes = new Dictionary<string, string> { ["RawMessageDelivery"] = "true" },
            ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = sub }), "NotFound"));

        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        var roleName = FidelityContext.UniqueName("sim2real-behav-orgperim-role-");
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
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        JsonNode? identity = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = JsonList(["sqs:SendMessage", .. Sentinels]),
                ["Resource"] = queueArn,
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = "send", PolicyDocument = Dumps(identity) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = "send" }),
            "NoSuchEntity"));
        var sessionArn = $"arn:aws:sts::{account}:assumed-role/{roleName}/{Session}";

        // The topic's delivery is allowed by a service-principal statement pinned to this topic.
        JsonNode? allowTopic = new JsonObject
        {
            ["Sid"] = "TopicDelivery",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "sns.amazonaws.com" },
            ["Action"] = "sqs:SendMessage",
            ["Resource"] = queueArn,
            ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = topicArn } },
        };

        AmazonSQSClient? caller = null;
        var expectedBodies = new HashSet<string>();
        var observed = new Dictionary<string, (string, string?, string?)>();

        foreach (var (i, (variant, condition, expected, viaTopic)) in (Variants.Select((x, i) => (i, x))))
        {
            var on = Sentinels[i % 2];
            var off = Sentinels[(i + 1) % 2];
            // Marks this version: the role is refused `on` and allowed `off` once it is in force.
            JsonNode? policy = new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    allowTopic?.DeepClone(),
                    new JsonObject
                    {
                        ["Sid"] = "DenySend",
                        ["Effect"] = "Deny",
                        ["Principal"] = "*",
                        ["Action"] = "sqs:SendMessage",
                        ["Resource"] = queueArn,
                        ["Condition"] = condition?.DeepClone(),
                    },
                    new JsonObject { ["Sid"] = "Marker", ["Effect"] = "Deny", ["Principal"] = "*", ["Action"] = on, ["Resource"] = queueArn }),
            };
            // pacing between mutating calls
            await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));

            try
            {
                await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
                {
                    QueueUrl = url,
                    Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(policy) },
                });
            }
            catch (AmazonServiceException exc)
            {
                // A policy SQS refuses is the variant's answer; the previous version stays in force.
                var err = exc;
                observed[variant] = ("SetQueueAttributes", err.ErrorCode, Plain(err.Message));
                continue;
            }

            if (caller is null)
            {
                caller = ctx.Client(credentials: await Assume(ctx, roleArn));
            }

            await AwaitVersion(ctx, caller, url, on, off);

            var body = $"direct send under {variant}";
            Func<Task<SendMessageResponse>> send = () => caller.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body });
            observed[variant] = expected == "allowed" ? await UntilAllowed(ctx, send) : await Outcome(ctx, send);

            if (observed[variant] == ("OK", null, null))
            {
                expectedBodies.Add(body);
            }

            if (viaTopic)
            {
                var note = $"topic delivery under {variant}";
                await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
                await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = note });
                expectedBodies.Add(note);
            }
        }

        List<string> wrong = [];

        foreach (var (variant, _, expected, _) in Variants)
        {
            (string, string?, string?) want;
            if (expected == "allowed")
            {
                want = ("OK", null, null);
            }
            else if (expected == "refused")
            {
                want = ("SetQueueAttributes", "InvalidAttributeValue", "Invalid value for the parameter Policy.");
            }
            else
            {
                want = ("AccessDenied", $"User: {sessionArn} is not authorized to perform: sqs:sendmessage on resource: {queueArn} with an explicit deny in a resource-based policy", null);
            }

            if (observed[variant] != want)
            {
                var got = Py.Repr(observed[variant]).Replace(sessionArn, "<session>", StringComparison.Ordinal).Replace(queueArn, "<queue>", StringComparison.Ordinal);
                wrong.Add($"{variant}: got {got}");
            }
        }

        // Only the mismatches, with the ARNs abbreviated, so every one fits the report.
        Ensure(wrong.Count == 0, string.Join("; ", wrong));

        // Read back at the destination: the allowed direct send and the topic delivery arrived, and
        // no refused send did.
        var received = await DrainUntil(ctx, sqs, url, expectedBodies);
        Ensure(
            received.SetEquals(expectedBodies),
            $"the queue must hold exactly {Py.Repr(expectedBodies.Order(StringComparer.Ordinal).ToList())}, received {Py.Repr(received.Order(StringComparer.Ordinal).ToList())}");
    }

    /// <summary>
    /// A denial message without the per-request authorization-details suffix.
    /// </summary>
    private static string? Plain(string? message)
    {
        return !string.IsNullOrEmpty(message) ? Details.Replace(message, "") : message;
    }

    /// <summary>
    /// Receive until the expected bodies are in, then for a further 10 s, so a refused send that arrived
    /// anyway is caught. A long visibility timeout hands each message out once.
    /// </summary>
    private static async Task<HashSet<string>> DrainUntil(FidelityContext ctx, AmazonSQSClient sqs, string url, HashSet<string> expected)
    {
        var seen = new HashSet<string>();
        var deadline = FidelityTime.Monotonic() + Budget(ctx, PollS);
        double? settle = null;

        while (true)
        {
            foreach (var m in ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 1,
                VisibilityTimeout = 600,
            })).Messages ?? []))
            {
                seen.Add(m.Body);
            }

            if (settle is null && expected.IsSubsetOf(seen))
            {
                settle = FidelityTime.Monotonic() + 10.0;
            }

            if (settle is not null && FidelityTime.Monotonic() >= settle)
            {
                return seen;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                return seen;
            }
        }
    }

    private static double Budget(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 5.0));
    }

    private static bool OutOfTime(FidelityContext ctx)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is not null && left <= 6.0;
    }

    /// <summary>
    /// ("OK", none, none) or (code, message, none), as a successful send's MessageId is not graded; only a
    /// fresh credential's codes are retried.
    /// </summary>
    private static async Task<(string, string?, string?)> Outcome<T>(FidelityContext ctx, Func<Task<T>> fn)
    {
        var deadline = FidelityTime.Monotonic() + Budget(ctx, 60.0);

        while (true)
        {
            try
            {
                await fn();
                return ("OK", null, null);
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (Propagation.Contains(err.ErrorCode) && FidelityTime.Monotonic() < deadline)
                {
                    await FidelityTime.Delay(TimeSpan.FromSeconds(2));
                    continue;
                }

                return (err.ErrorCode, Plain(err.Message), null);
            }
        }
    }

    /// <summary>
    /// _outcome(fn), retried on AccessDenied every 2 s until it succeeds or cap_s passes.
    /// </summary>
    private static async Task<(string, string?, string?)> UntilAllowed<T>(FidelityContext ctx, Func<Task<T>> fn, double capS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + Budget(ctx, capS);

        while (true)
        {
            var got = await Outcome(ctx, fn);

            if (got.Item1 != "AccessDenied" || FidelityTime.Monotonic() >= deadline)
            {
                if (got.Item1 == "AccessDenied" && OutOfTime(ctx))
                {
                    throw Fail("an allowed send: the run budget ended first; not graded");
                }

                return got;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// Wait until the new queue policy answers: `on` refused and `off` allowed, several times in a row. The
    /// marker actions are reads no asserted outcome depends on.
    /// </summary>
    private static async Task AwaitVersion(FidelityContext ctx, AmazonSQSClient client, string url, string on, string off)
    {
        var calls = new Dictionary<string, Func<Task<Amazon.Runtime.AmazonWebServiceResponse>>>
        {
            ["sqs:GetQueueAttributes"] = async () => await client.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url,
                AttributeNames = ["QueueArn"],
            }),
            ["sqs:ListQueueTags"] = async () => await client.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = url }),
        };
        var deadline = FidelityTime.Monotonic() + Budget(ctx, PollS);
        var streak = 0;
        (string, string)? last = null;

        while (true)
        {
            last = ((await Outcome(ctx, calls[on])).Item1, (await Outcome(ctx, calls[off])).Item1);
            streak = last == ("AccessDenied", "OK") ? streak + 1 : 0;

            if (streak >= Streak)
            {
                return;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                if (OutOfTime(ctx))
                {
                    throw Fail("queue policy version: the run budget ended first; not graded");
                }

                throw Fail($"the queue policy refusing {on} not in force within {PollS}s; last ({on}, {off}) outcomes {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn)
    {
        var sts = ctx.Sts;
        var deadline = FidelityTime.Monotonic() + Budget(ctx, 90.0);

        Credentials c = default!;
        while (true)
        {
            try
            {
                c = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        return c;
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
