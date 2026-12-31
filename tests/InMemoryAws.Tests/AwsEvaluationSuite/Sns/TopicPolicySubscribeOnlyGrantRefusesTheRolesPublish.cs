// Translated from behavioral/sns/check_topic_policy_subscribe_only_grant_refuses_the_roles_publish.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using SnsTag = Amazon.SimpleNotificationService.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-policy-subscribe-only-grant-refuses-the-roles-publish</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicPolicySubscribeOnlyGrantRefusesTheRolesPublish
{
    private const string Check = "topic-policy-subscribe-only-grant-refuses-the-roles-publish";

    private const string Sid = "RoleGrant";

    /// <summary>
    /// A role granted only SNS:Subscribe by the topic policy can subscribe, but its Publish is refused with
    /// AuthorizationError and never delivered; adding SNS:Publish to that statement makes its next Publish
    /// deliver.
    /// </summary>
    [Test]
    [DisplayName("sns.topic-policy-subscribe-only-grant-refuses-the-roles-publish")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var partition = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.Split(":").ToList()[1];

        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-sns-subonly-"),
            Tags = [new SnsTag { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }));
        var (queueUrl, queueArn) = await CreateQueue(ctx, topicArn);
        var sub = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn,
            Protocol = "sqs",
            Endpoint = queueArn,
            ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = sub }));

        var (roleName, roleArn) = await CreateBareRole(ctx, partition);
        var original = JsonNode.Parse(
            ((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topicArn })).Attributes ?? [])["Policy"]);

        string Policy(JsonNode? actions)
        {
            var doc = original!.DeepClone();
            doc!["Statement"] = ToJson(
                (List<JsonNode?>)[.. original!["Statement"]!.AsArray(), .. new List<JsonNode?>
                {
                    new JsonObject
                    {
                        ["Sid"] = Sid,
                        ["Effect"] = "Allow",
                        ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                        ["Action"] = actions?.DeepClone(),
                        ["Resource"] = topicArn,
                    },
                }]);
            return Dumps(doc);
        }

        await SetPolicyUntilAccepted(sns, topicArn, Policy(new JsonArray((JsonNode?)"SNS:Subscribe")));
        var session = "sim2real-sns-subonly";
        var roleSns = await ClientAsRole(ctx, roleArn, session);

        // Positive control: the granted action works for this role.
        var endpoint = $"arn:{partition}:sqs:{ctx.Region}:{ctx.Account}:{FidelityContext.UniqueName("sim2real-behav-sns-q-")}";
        var roleSub = await UntilAuthorized(
            async () => (await roleSns.SubscribeAsync(new SubscribeRequest
            {
                TopicArn = topicArn,
                Protocol = "sqs",
                Endpoint = endpoint,
                ReturnSubscriptionArn = true,
            })).SubscriptionArn);
        ctx.OnCleanup(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = roleSub }));

        var deniedBody = FidelityContext.UniqueName("sim2real-denied-");
        var (code, message) = await Error(() => roleSns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = deniedBody }));
        var assumed = $"arn:{partition}:sts::{ctx.Account}:assumed-role/{roleName}/{session}";
        var expected = $"User: {assumed} is not authorized to perform: SNS:Publish on resource: {topicArn} because no identity-based policy allows the SNS:Publish action";
        Ensure(
            (code, message) == ("AuthorizationError", expected),
            $"a role granted only SNS:Subscribe must be refused Publish with AuthorizationError {Py.Repr(expected)}; got {Py.Repr(code)} {Py.Repr(message)}");

        // The owner's later publish arriving shows the refused one had time to arrive and did not.
        var controlBody = FidelityContext.UniqueName("sim2real-owner-");
        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = controlBody });
        var got = await DrainUntil(sqs, queueUrl, new HashSet<string> { controlBody }, 60);
        Ensure(got.Any(x => Py.Equal(x, controlBody)), $"the owner's control publish never reached the subscriber; got {Py.Repr(got)}");
        Ensure(!got.Any(x => Py.Equal(x, deniedBody)), "the refused Publish was delivered to the subscriber anyway");

        await SetPolicyUntilAccepted(sns, topicArn, Policy(new JsonArray("SNS:Subscribe", "SNS:Publish")));
        var grantedBody = FidelityContext.UniqueName("sim2real-granted-");
        var mid = await UntilAuthorized(
            async () => (await roleSns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = grantedBody })).MessageId);
        Ensure(!string.IsNullOrEmpty(mid), "the role's Publish, once granted, must return a MessageId");
        got = await DrainUntil(sqs, queueUrl, new HashSet<string> { grantedBody }, 60);
        Ensure(got.Any(x => Py.Equal(x, grantedBody)), $"the role's granted Publish never reached the subscriber; got {Py.Repr(got)}");
        Ensure(!got.Any(x => Py.Equal(x, deniedBody)), "the earlier refused Publish surfaced at the subscriber later");
    }

    /// <summary>
    /// (code, message) of the ClientError `fn` raises; an unexpected success raises too.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be refused, but it succeeded: {Py.Repr(result)}");

    private static async Task<(string, string)> CreateQueue(FidelityContext ctx, string topicArn)
    {
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-sns-subq-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        var arn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string>
            {
                ["Policy"] = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Principal"] = new JsonObject { ["Service"] = "sns.amazonaws.com" },
                        ["Action"] = "sqs:SendMessage",
                        ["Resource"] = arn,
                        ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = topicArn } },
                    }),
                }),
            },
        });
        return (url, arn);
    }

    /// <summary>
    /// A role the account root may assume, with no identity policy of its own.
    /// </summary>
    private static async Task<(string, string)> CreateBareRole(FidelityContext ctx, string partition)
    {
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-sns-r-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }));
        return (name, arn);
    }

    /// <summary>
    /// A client signed by an assumed session of `role_arn`; retries only while IAM has not yet propagated
    /// the new role's trust policy.
    /// </summary>
    private static async Task<AmazonSimpleNotificationServiceClient> ClientAsRole(FidelityContext ctx, string roleArn, string session)
    {
        var sts = ctx.Sts;
        var deadline = FidelityTime.Monotonic() + 90;

        Credentials creds = default!;
        while (true)
        {
            try
            {
                creds = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = session })).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }

        return ctx.SnsClient(credentials: creds);
    }

    /// <summary>
    /// SetTopicAttributes(Policy); a just-created role can be rejected as a Principal with InvalidParameter
    /// until IAM propagates it, so that one code is retried, bounded.
    /// </summary>
    private static async Task SetPolicyUntilAccepted(AmazonSimpleNotificationServiceClient sns, string topicArn, string policy)
    {
        var deadline = FidelityTime.Monotonic() + 90;

        while (true)
        {
            try
            {
                await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
                {
                    TopicArn = topicArn,
                    AttributeName = "Policy",
                    AttributeValue = policy,
                });
                break;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "InvalidParameter" || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }

        var stored = JsonNode.Parse(
            ((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topicArn })).Attributes ?? [])["Policy"]);
        var sids = stored!["Statement"]!.AsArray().Select(st => (st?["Sid"] ?? "")!.GetValue<string>()).Order(StringComparer.Ordinal).ToList();
        var want = JsonNode.Parse(
            policy)!["Statement"]!.AsArray().Select(st => (st?["Sid"] ?? "")!.GetValue<string>()).Order(StringComparer.Ordinal).ToList();
        Ensure(sids.SequenceEqual(want), $"the stored topic policy carries statements {Py.Repr(sids)}, expected {Py.Repr(want)}");
    }

    /// <summary>
    /// Run `fn`, retrying AuthorizationError only while a just-written grant propagates.
    /// </summary>
    private static async Task<string> UntilAuthorized(Func<Task<string>> fn)
    {
        var deadline = FidelityTime.Monotonic() + 90;

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AuthorizationError" || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }
    }

    private static async Task<List<JsonNode?>> DrainUntil(AmazonSQSClient sqs, string url, HashSet<string> wanted, double timeoutS)
    {
        List<JsonNode?> outValue = [];
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (FidelityTime.Monotonic() < deadline && !wanted.IsSubsetOf(outValue.Select(x => x!.GetValue<string>())))
        {
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });

            foreach (var msg in (resp.Messages ?? []))
            {
                outValue.Add(JsonNode.Parse(msg.Body)!["Message"]?.DeepClone());
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        return outValue;
    }
}
