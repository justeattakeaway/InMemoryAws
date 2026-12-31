// Translated from behavioral/events__iam__sns__sqs__sts/check_put_targets_target_arn_condition_restricts_to_sqs.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using EventsTag = Amazon.EventBridge.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using SnsTag = Amazon.SimpleNotificationService.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsIamSnsSqsSts;

/// <summary>events__iam__sns__sqs__sts.put-targets-target-arn-condition-restricts-to-sqs</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsTargetArnConditionRestrictsToSqs
{
    private const string Check = "put-targets-target-arn-condition-restricts-to-sqs";

    private const string Session = "sim2real-behav";
    // A session token AssumeRole just minted can be refused for a few seconds.
    private static readonly (string, string) TokenNotYetValid = ("UnrecognizedClientException", "The security token included in the request is invalid.");

    /// <summary>
    /// A ForAnyValue:ArnLike events:TargetArn condition on PutTargets admits an SQS target and refuses an
    /// SNS one, which is not added to the rule.
    /// </summary>
    [Test]
    [DisplayName("events__iam__sns__sqs__sts.put-targets-target-arn-condition-restricts-to-sqs")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var iam = ctx.Iam;
        var sqs = ctx.Sqs;
        var sns = ctx.Sns;

        var bus = FidelityContext.UniqueName("sim2real-behav-bus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = [new EventsTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        var rule = FidelityContext.UniqueName("sim2real-behav-rule-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray((JsonNode?)FidelityContext.UniqueName("sim2real.")) }),
        })).RuleArn;
        ctx.OnCleanup(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }));

        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-q-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = queueUrl }));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-topic-"),
            Tags = [new SnsTag { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }));

        var (roleName, roleArn) = await Role(
            ctx,
            iam,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "events:PutTargets",
                    ["Resource"] = ruleArn,
                    ["Condition"] = new JsonObject { ["ForAnyValue:ArnLike"] = new JsonObject { ["events:TargetArn"] = "arn:aws:sqs:*" } },
                }),
            });
        var scoped = ctx.EventsClient(credentials: await Assume(ctx, roleArn));
        var denied = ("AccessDeniedException", $"User: arn:aws:sts::{ctx.Account}:assumed-role/{roleName}/{Session} is not authorized to perform: events:PutTargets on resource: {ruleArn} because no identity-based policy allows the events:PutTargets action");

        // --- the condition admits an SQS target, and it lands in ListTargetsByRule. ---
        await UntilAdmitted(
            () => scoped.PutTargetsAsync(new PutTargetsRequest
            {
                Rule = rule,
                EventBusName = bus,
                Targets = [new Target { Id = "sqs", Arn = queueArn }],
            }),
            denied);
        ctx.OnCleanup(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["sqs"] }));
        var targets = ((await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? []);
        Ensure(
            Py.Equal(targets.ToDictionary(t => t.Id, t => t.Arn), new Dictionary<string, string> { ["sqs"] = queueArn }),
            $"targets after the admitted PutTargets were {Py.Repr(targets)}");

        // --- the condition refuses an SNS target, which is not added. ---
        var (code, message) = await Error(() => scoped.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [new Target { Id = "sns", Arn = topicArn }],
        }));
        Ensure(denied == (code, message), $"the SNS PutTargets gave {Py.Repr(code)} {Py.Repr(message)}");
        targets = ((await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? []);
        Ensure(
            Py.Equal(targets.ToDictionary(t => t.Id, t => t.Arn), new Dictionary<string, string> { ["sqs"] = queueArn }),
            $"the refused PutTargets must add nothing; targets are now {Py.Repr(targets)}");
    }

    /// <summary>
    /// A role the account may assume, carrying exactly `policy` as its one inline policy.
    /// </summary>
    private static async Task<(string, string)> Role(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, JsonNode? policy)
    {
        var name = FidelityContext.UniqueName("sim2real-behav-role-");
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
        var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = name, PolicyName = "scoped", PolicyDocument = Dumps(policy) });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "scoped" }));
        return (name, arn);
    }

    /// <summary>
    /// Credentials for `role_arn`, retrying only the refusal a not-yet-propagated trust policy gives.
    /// </summary>
    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn, double timeoutS = 60.0)
    {
        var sts = ctx.Sts;
        var caller = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var unpropagated = ("AccessDenied", $"User: {caller} is not authorized to perform: sts:AssumeRole on resource: {roleArn}");
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                var c = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials;
                return c;
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (unpropagated != (err.ErrorCode, err.Message) || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }
    }

    /// <summary>
    /// (Error.Code, Error.Message) of the ClientError fn() raises; an unexpected success fails. A
    /// just-minted session token can be refused as unrecognized for a few seconds; that is retried, never
    /// returned.
    /// </summary>
    private static async Task<(string, string)> Error(Func<Task<PutTargetsResponse>> fn, double timeoutS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            PutTargetsResponse result = default!;
            try
            {
                result = await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (TokenNotYetValid == (err.ErrorCode, err.Message) && FidelityTime.Monotonic() < deadline)
                {
                    await FidelityTime.Delay(TimeSpan.FromSeconds(3));
                    continue;
                }

                return (err.ErrorCode, err.Message);
            }

            throw Fail($"expected the call to be refused, but it succeeded: {Py.Repr(result)}");
        }
    }

    /// <summary>
    /// Retry fn() while a just-attached identity policy propagates: only `denied` or a not-yet-valid
    /// session token is retried.
    /// </summary>
    private static async Task<PutTargetsResponse> UntilAdmitted(Func<Task<PutTargetsResponse>> fn, (string, string) denied, double timeoutS = 90.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (!new[] { denied, TokenNotYetValid }.Contains((err.ErrorCode, err.Message)))
                {
                    throw;
                }

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException($"the role's identity policy never admitted the call in {timeoutS}s: {exc.Message}", exc);
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }
    }
}
