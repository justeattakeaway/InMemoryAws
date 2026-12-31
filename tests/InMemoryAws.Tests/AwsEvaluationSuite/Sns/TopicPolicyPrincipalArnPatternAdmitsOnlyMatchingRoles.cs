// Translated from behavioral/sns/check_topic_policy_principal_arn_pattern_admits_only_matching_roles.py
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

/// <summary>sns.topic-policy-principal-arn-pattern-admits-only-matching-roles</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicPolicyPrincipalArnPatternAdmitsOnlyMatchingRoles
{
    private const string Check = "topic-policy-principal-arn-pattern-admits-only-matching-roles";

    /// <summary>
    /// A topic policy granting SNS:Publish to Principal * under an ArnLike aws:PrincipalArn pattern admits
    /// only matching roles: a matching role's messages are delivered, while a non-matching role is refused
    /// with AuthorizationError and nothing it sent arrives.
    /// </summary>
    [Test]
    [DisplayName("sns.topic-policy-principal-arn-pattern-admits-only-matching-roles")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var partition = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.Split(":").ToList()[1];

        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-sns-pattern-"),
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

        // Neither role has an identity policy; only the topic policy can admit them.
        var family = FidelityContext.UniqueName("sim2real-behav-sns-");
        var (insideName, insideArn) = await CreateBareRole(ctx, partition, $"{family}-pub-a");
        var (outsideName, outsideArn) = await CreateBareRole(ctx, partition, $"{family}-ops-a");
        var original = JsonNode.Parse(
            ((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topicArn })).Attributes ?? [])["Policy"]);
        var doc = original!.DeepClone();
        doc!["Statement"] = ToJson(
            (List<JsonNode?>)[.. original!["Statement"]!.AsArray(), .. new List<JsonNode?>
            {
                new JsonObject
                {
                    ["Sid"] = "PublisherRolesByPattern",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = "*" },
                    ["Action"] = "SNS:Publish",
                    ["Resource"] = topicArn,
                    ["Condition"] = new JsonObject
                    {
                        ["ArnLike"] = new JsonObject { ["aws:PrincipalArn"] = $"arn:{partition}:iam::{ctx.Account}:role/{family}-pub-*" },
                    },
                },
            }]);
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topicArn,
            AttributeName = "Policy",
            AttributeValue = Dumps(doc),
        });

        var inside = await ClientAsRole(ctx, insideArn, "sim2real-sns-in");
        var outside = await ClientAsRole(ctx, outsideArn, "sim2real-sns-out");

        var granted = FidelityContext.UniqueName("sim2real-inside-");
        await UntilAuthorized(() => inside.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = granted }));
        var denied = FidelityContext.UniqueName("sim2real-outside-");
        var (code, message) = await Error(() => outside.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = denied }));
        var assumed = $"arn:{partition}:sts::{ctx.Account}:assumed-role/{outsideName}/sim2real-sns-out";
        var expected = $"User: {assumed} is not authorized to perform: SNS:Publish on resource: {topicArn} because no identity-based policy allows the SNS:Publish action";
        Ensure(
            (code, message) == ("AuthorizationError", expected),
            $"a role outside the aws:PrincipalArn pattern must be refused with AuthorizationError {Py.Repr(expected)}; got {Py.Repr(code)} {Py.Repr(message)}");
        var again = FidelityContext.UniqueName("sim2real-inside-again-");
        await inside.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = again });
        var got = await DrainUntil(sqs, queueUrl, new HashSet<string> { granted, again }, 60);
        Ensure(
            (new HashSet<string> { granted, again }).IsSubsetOf(got.Select(x => x!.GetValue<string>()).ToHashSet()),
            $"the matching role's messages must be delivered; got {Py.Repr(got)}");
        Ensure(!got.Any(x => Py.Equal(x, denied)), "the refused Publish from the non-matching role was delivered anyway");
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
    /// A role named `name` the account root may assume, with no identity policy of its own.
    /// </summary>
    private static async Task<(string, string)> CreateBareRole(FidelityContext ctx, string partition, string name)
    {
        var iam = ctx.Iam;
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
    /// Run `fn`, retrying AuthorizationError only while a just-written grant propagates.
    /// </summary>
    private static async Task<PublishResponse> UntilAuthorized(Func<Task<PublishResponse>> fn)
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
