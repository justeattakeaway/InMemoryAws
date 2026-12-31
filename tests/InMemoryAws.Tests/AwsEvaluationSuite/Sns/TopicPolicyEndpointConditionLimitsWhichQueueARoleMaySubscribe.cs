// Translated from behavioral/sns/check_topic_policy_endpoint_condition_limits_which_queue_a_role_may_subscribe.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using SnsTag = Amazon.SimpleNotificationService.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-policy-endpoint-condition-limits-which-queue-a-role-may-subscribe</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicPolicyEndpointConditionLimitsWhichQueueARoleMaySubscribe
{
    private const string Check = "topic-policy-endpoint-condition-limits-which-queue-a-role-may-subscribe";

    private const string Sid = "RoleMaySubscribeOneEndpoint";

    /// <summary>
    /// A topic-policy SNS:Subscribe grant conditioned on sns:Endpoint admits only that endpoint: another
    /// queue is refused with AuthorizationError and creates nothing, and widening the condition to name it
    /// makes the identical Subscribe succeed.
    /// </summary>
    [Test]
    [DisplayName("sns.topic-policy-endpoint-condition-limits-which-queue-a-role-may-subscribe")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var partition = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.Split(":").ToList()[1];
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-sns-epcond-"),
            Tags = [new SnsTag { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }));

        // sqs subscriptions auto-confirm without the queue existing, so the endpoints are ARNs
        // minted from names only this run can hold.
        var queueAllowed = $"arn:{partition}:sqs:{ctx.Region}:{ctx.Account}:{FidelityContext.UniqueName("sim2real-behav-sns-qa-")}";
        var queueOther = $"arn:{partition}:sqs:{ctx.Region}:{ctx.Account}:{FidelityContext.UniqueName("sim2real-behav-sns-qb-")}";

        // The role has no identity policy, so the topic policy is its only source of permission.
        var (roleName, roleArn) = await CreateBareRole(ctx, partition);
        var original = JsonNode.Parse(
            ((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topicArn })).Attributes ?? [])["Policy"]);

        string Policy(JsonNode? endpoints)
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
                        ["Action"] = "SNS:Subscribe",
                        ["Resource"] = topicArn,
                        ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["sns:Endpoint"] = endpoints?.DeepClone() } },
                    },
                }]);
            return Dumps(doc);
        }

        await SetPolicyUntilAccepted(sns, topicArn, Policy(new JsonArray((JsonNode?)queueAllowed)));

        var session = "sim2real-sns-epcond";
        var roleSns = await ClientAsRole(ctx, roleArn, session);

        // Positive control: the endpoint the condition names is accepted for this role.
        var allowedSub = await SubscribeUntilAuthorized(roleSns, topicArn, queueAllowed);
        ctx.OnCleanup(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = allowedSub }));
        Ensure(
            allowedSub.StartsWith(topicArn + ":", StringComparison.Ordinal),
            $"the role's Subscribe of the named endpoint returned {Py.Repr(allowedSub)}, not a subscription ARN under the topic");

        // A different endpoint, same role, same topic, same action.
        var (code, message) = await Error(() => roleSns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn,
            Protocol = "sqs",
            Endpoint = queueOther,
            ReturnSubscriptionArn = true,
        }));
        var assumed = $"arn:{partition}:sts::{ctx.Account}:assumed-role/{roleName}/{session}";
        var expected = $"User: {assumed} is not authorized to perform: SNS:Subscribe on resource: {topicArn} because no identity-based policy allows the SNS:Subscribe action";
        Ensure(
            (code, message) == ("AuthorizationError", expected),
            $"a Subscribe of an endpoint the sns:Endpoint condition does not name must be refused with AuthorizationError {Py.Repr(expected)}; got {Py.Repr(code)} {Py.Repr(message)}");
        var endpoints = await Endpoints(sns, topicArn);
        Ensure(
            endpoints.SetEquals([queueAllowed]),
            $"the refused Subscribe must create nothing: the topic must list only the allowed endpoint, but it lists {endpoints.Count} endpoint(s), other-queue present={Py.Repr(endpoints.Contains(queueOther))}");

        // Repair: name the second endpoint in the condition as well; the identical call succeeds.
        await SetPolicyUntilAccepted(sns, topicArn, Policy(new JsonArray(queueAllowed, queueOther)));
        var otherSub = await SubscribeUntilAuthorized(roleSns, topicArn, queueOther);
        ctx.OnCleanup(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = otherSub }));
        endpoints = await Endpoints(sns, topicArn);
        Ensure(
            endpoints.SetEquals([queueAllowed, queueOther]),
            $"after the condition names both endpoints the topic must list both; it lists {endpoints.Count} endpoint(s), other-queue present={Py.Repr(endpoints.Contains(queueOther))}");
    }

    /// <summary>
    /// (code, message) of the ClientError `fn` raises; an unexpected success raises too.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be refused, but it succeeded: {Py.Repr(result)}");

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
    /// Subscribe as the role, retrying AuthorizationError only while a just-written grant propagates; a
    /// grant that never takes effect fails loudly.
    /// </summary>
    private static async Task<string> SubscribeUntilAuthorized(AmazonSimpleNotificationServiceClient roleSns, string topicArn, string endpoint)
    {
        var deadline = FidelityTime.Monotonic() + 90;

        while (true)
        {
            try
            {
                return (await roleSns.SubscribeAsync(new SubscribeRequest
                {
                    TopicArn = topicArn,
                    Protocol = "sqs",
                    Endpoint = endpoint,
                    ReturnSubscriptionArn = true,
                })).SubscriptionArn;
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

    private static async Task<HashSet<string>> Endpoints(AmazonSimpleNotificationServiceClient sns, string topicArn)
    {
        var outValue = new HashSet<string>();

        await foreach (var page in sns.Paginators.ListSubscriptionsByTopic(new ListSubscriptionsByTopicRequest { TopicArn = topicArn }).Responses)
        {
            outValue.UnionWith((page.Subscriptions ?? []).Select(s => s.Endpoint));
        }

        return outValue;
    }
}
