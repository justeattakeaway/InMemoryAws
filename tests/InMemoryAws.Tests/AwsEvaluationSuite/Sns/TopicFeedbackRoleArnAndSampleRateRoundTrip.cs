// Translated from behavioral/sns/check_topic_feedback_role_arn_and_sample_rate_round_trip.py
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

/// <summary>sns.topic-feedback-role-arn-and-sample-rate-round-trip</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicFeedbackRoleArnAndSampleRateRoundTrip
{
    private const string Check = "topic-feedback-role-arn-and-sample-rate-round-trip";

    /// <summary>
    /// SQS and Lambda feedback attributes (SuccessFeedbackRoleArn, SuccessFeedbackSampleRate,
    /// FailureFeedbackRoleArn) round-trip independently: writing SQS's leaves Lambda's unset, and writing
    /// Lambda's leaves SQS's untouched, every value reading back exactly.
    /// </summary>
    [Test]
    [DisplayName("sns.topic-feedback-role-arn-and-sample-rate-round-trip")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-sns-feedback-"),
            Tags = [new SnsTag { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }));

        var successRole = await FeedbackRole(ctx, "ok");
        var failureRole = await FeedbackRole(ctx, "err");
        // SetTopicAttributes checks the caller's iam:PassRole on the role ARN, so a dedicated caller
        // role holding that permission makes the writes.
        var caller = await Caller(ctx, topicArn, [successRole, failureRole]);
        var deadline = FidelityTime.Monotonic() + 90;

        async Task Set(string name, string value)
        {
            await SetWithRetry(
                () => caller.SetTopicAttributesAsync(new SetTopicAttributesRequest
                {
                    TopicArn = topicArn,
                    AttributeName = name,
                    AttributeValue = value,
                }),
                deadline);
        }

        var baseValue = await Attrs(sns, topicArn);
        string[] feedbackNames = ["SQSSuccessFeedbackRoleArn", "SQSSuccessFeedbackSampleRate", "SQSFailureFeedbackRoleArn", "LambdaSuccessFeedbackRoleArn", "LambdaSuccessFeedbackSampleRate", "LambdaFailureFeedbackRoleArn"];
        var present = (feedbackNames.Where(n => baseValue.ContainsKey(n))).Order(StringComparer.Ordinal).ToList();
        Ensure(present.Count == 0, $"a new topic must report no feedback attributes until set, got {Py.Repr(present)}");

        List<(string, string)> sqsWrites = 
        [
            ("SQSSuccessFeedbackRoleArn", successRole),
            ("SQSSuccessFeedbackSampleRate", "42"),
            ("SQSFailureFeedbackRoleArn", failureRole),
        ];
        foreach (var (name, value) in sqsWrites)
        {
            await Set(name, value);
        }

        var afterSqs = await Attrs(sns, topicArn);
        var expectedSqs = sqsWrites.ToDictionary(x => x.Item1, x => (string?)x.Item2);
        var seenSqs = expectedSqs.Keys.ToDictionary(k => k, k => afterSqs.GetValueOrDefault(k));
        Ensure(Py.Equal(seenSqs, expectedSqs), $"after the three SQS feedback writes, expected {Py.Repr(expectedSqs)}, got {Py.Repr(seenSqs)}");
        var lambdaPresent = (feedbackNames.Where(n => n.StartsWith("Lambda", StringComparison.Ordinal) && afterSqs.ContainsKey(n))).Order(StringComparer.Ordinal).ToList();
        Ensure(lambdaPresent.Count == 0, $"writing the SQS feedback attributes must not create any Lambda ones, got {Py.Repr(lambdaPresent)}");

        List<(string, string)> lambdaWrites = 
        [
            ("LambdaSuccessFeedbackRoleArn", successRole),
            ("LambdaSuccessFeedbackSampleRate", "7"),
            ("LambdaFailureFeedbackRoleArn", failureRole),
        ];
        foreach (var (name, value) in lambdaWrites)
        {
            await Set(name, value);
        }

        var final = await Attrs(sns, topicArn);
        var expectedAll = sqsWrites.Concat(lambdaWrites).ToDictionary(x => x.Item1, x => (string?)x.Item2);
        var seenAll = expectedAll.Keys.ToDictionary(k => k, k => final.GetValueOrDefault(k));
        Ensure(
            Py.Equal(seenAll, expectedAll),
            $"writing the Lambda feedback attributes must leave the earlier SQS ones untouched and add its own; expected {Py.Repr(expectedAll)}, got {Py.Repr(seenAll)}");
    }

    private static async Task<Dictionary<string, string>> Attrs(AmazonSimpleNotificationServiceClient sns, string arn)
    {
        return ((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arn })).Attributes ?? []);
    }

    /// <summary>
    /// A real IAM role SNS may assume to write CloudWatch Logs on its behalf. SetTopicAttributes checks the
    /// CALLER's iam:PassRole on this ARN, so the role itself only needs to exist and trust
    /// sns.amazonaws.com; nothing ever actually assumes it.
    /// </summary>
    private static async Task<string> FeedbackRole(FidelityContext ctx, string suffix)
    {
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName($"sim2real-behav-sns-fb-{suffix}-");
        var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = "sns.amazonaws.com" },
                    ["Action"] = "sts:AssumeRole",
                }),
            }),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }));
        return arn;
    }

    /// <summary>
    /// An SNS client signed as a role this check creates, which may SetTopicAttributes on `topic_arn` and
    /// pass every ARN in `passable_role_arns`.
    /// </summary>
    private static async Task<AmazonSimpleNotificationServiceClient> Caller(FidelityContext ctx, string topicArn, List<string> passableRoleArns)
    {
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var name = FidelityContext.UniqueName("sim2real-behav-sns-fb-caller-");
        var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                    ["Action"] = "sts:AssumeRole",
                }),
            }),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = name,
            PolicyName = "set-feedback-attrs",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "sns:SetTopicAttributes", ["Resource"] = topicArn },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:PassRole", ["Resource"] = ToJson(passableRoleArns.ToList()) }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "set-feedback-attrs" }));
        var deadline = FidelityTime.Monotonic() + 90;

        Credentials creds = default!;
        while (true)
        {
            try
            {
                creds = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = arn, RoleSessionName = "sim2real-fb-caller" })).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                // A just-created role's trust policy propagates; nothing to poll.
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
    /// A fresh caller identity's own permissions (not the passed role's trust) propagate; retry
    /// AccessDenied/AuthorizationError until the deadline, then let it raise.
    /// </summary>
    private static async Task<SetTopicAttributesResponse> SetWithRetry(Func<Task<SetTopicAttributesResponse>> fn, double deadline)
    {
        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode is not ("AccessDenied" or "AuthorizationError") || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }
    }
}
